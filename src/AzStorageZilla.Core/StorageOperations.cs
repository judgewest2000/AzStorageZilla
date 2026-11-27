using Azure;
using Azure.Core;
using Azure.Data.Tables;
using Azure.Identity;
using Azure.Identity.Broker;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace AzStorageZilla.Core;

public sealed class StorageOperations
{
    private readonly ConnectionGroup _group;
    private readonly StorageConnection _connection;
    private readonly TokenCredential? _credential;

    public StorageOperations(ConnectionGroup group, StorageConnection connection, IntPtr parentWindow = default)
    {
        _group = group;
        _connection = connection;
        _credential = connection.Authentication switch
        {
            AuthenticationMode.Interactive => new InteractiveBrowserCredential(new InteractiveBrowserCredentialBrokerOptions(parentWindow) { UseDefaultBrokerAccount = true }),
            AuthenticationMode.Default => new DefaultAzureCredential(),
            _ => null
        };
    }

    private BlobServiceClient BlobService() => _connection.Authentication switch
    {
        AuthenticationMode.ConnectionString => new BlobServiceClient(_connection.Secret),
        AuthenticationMode.SasEndpoints => new BlobServiceClient(Endpoint(_connection.BlobEndpoint, "blob")),
        _ => new BlobServiceClient(AccountEndpoint("blob"), _credential!)
    };

    private TableServiceClient TableService() => _connection.Authentication switch
    {
        AuthenticationMode.ConnectionString => new TableServiceClient(_connection.Secret),
        AuthenticationMode.SasEndpoints => new TableServiceClient(Endpoint(_connection.TableEndpoint, "table")),
        _ => new TableServiceClient(AccountEndpoint("table"), _credential!)
    };

    private static Uri Endpoint(string value, string service)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uri.Query))
            throw new InvalidOperationException($"Provide an HTTPS {service} service endpoint with a SAS query string.");
        return uri;
    }

    private Uri AccountEndpoint(string service)
    {
        var account = _connection.AccountName.Trim();
        if (account.Length < 3 || account.Length > 24 || account.Any(c => !char.IsAsciiLetterLower(c) && !char.IsAsciiDigit(c)))
            throw new InvalidOperationException("The storage account name must contain 3 to 24 lowercase letters or digits.");
        return new Uri($"https://{account}.{service}.core.windows.net");
    }

    private void RequireWrite()
    {
        if (_group.IsReadOnly) throw new InvalidOperationException("This group is read-only.");
    }

    public async Task<List<string>> ContainersAsync()
    {
        var names = new List<string>();
        await foreach (var item in BlobService().GetBlobContainersAsync()) names.Add(item.Name);
        return names;
    }

    public async Task<List<string>> TablesAsync()
    {
        var names = new List<string>();
        await foreach (var item in TableService().QueryAsync()) names.Add(item.Name);
        return names;
    }

    public async Task<Page<BlobItem>> BlobsAsync(string container, string? continuation = null) =>
        await FirstPage(BlobService().GetBlobContainerClient(container).GetBlobsAsync().AsPages(continuation, 100));

    public async Task<Page<TableEntity>> EntitiesAsync(string table, string? filter, string? continuation = null) =>
        await FirstPage(TableService().GetTableClient(table).QueryAsync<TableEntity>(string.IsNullOrWhiteSpace(filter) ? null : filter, maxPerPage: 100).AsPages(continuation, 100));

    private static async Task<Page<T>> FirstPage<T>(IAsyncEnumerable<Page<T>> pages)
    {
        await foreach (var page in pages) return page;
        return Page<T>.FromValues([], null, new EmptyResponse());
    }

    public async Task DownloadAsync(string container, string blob, string path)
    {
        await BlobService().GetBlobContainerClient(container).GetBlobClient(blob).DownloadToAsync(path);
    }

    public async Task UploadAsync(string container, string blob, string path, bool overwrite)
    {
        RequireWrite();
        await BlobService().GetBlobContainerClient(container).GetBlobClient(blob).UploadAsync(path, overwrite);
    }

    public async Task DeleteBlobAsync(string container, string blob)
    {
        RequireWrite();
        await BlobService().GetBlobContainerClient(container).GetBlobClient(blob).DeleteAsync(DeleteSnapshotsOption.IncludeSnapshots);
    }

    public async Task CopyBlobToAsync(string sourceContainer, string sourceName, StorageOperations destination, string destinationContainer, string destinationName)
    {
        destination.RequireWrite();
        var source = BlobService().GetBlobContainerClient(sourceContainer).GetBlobClient(sourceName);
        var target = destination.BlobService().GetBlobContainerClient(destinationContainer).GetBlobClient(destinationName);
        var properties = (await source.GetPropertiesAsync()).Value;
        await using var stream = await source.OpenReadAsync(new BlobOpenReadOptions(false)
        {
            Conditions = new BlobRequestConditions { IfMatch = properties.ETag }
        });
        await target.UploadAsync(stream, new BlobUploadOptions
        {
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
            Metadata = properties.Metadata,
            HttpHeaders = new BlobHttpHeaders
            {
                ContentType = properties.ContentType,
                ContentEncoding = properties.ContentEncoding,
                ContentLanguage = properties.ContentLanguage,
                ContentDisposition = properties.ContentDisposition,
                CacheControl = properties.CacheControl
            }
        });
    }

    public async Task CreateContainerAsync(string name) { RequireWrite(); await BlobService().CreateBlobContainerAsync(name); }
    public async Task DeleteContainerAsync(string name) { RequireWrite(); await BlobService().DeleteBlobContainerAsync(name); }
    public async Task CreateTableAsync(string name) { RequireWrite(); await TableService().CreateTableAsync(name); }
    public async Task DeleteTableAsync(string name) { RequireWrite(); await TableService().DeleteTableAsync(name); }
    public async Task AddEntityAsync(string table, TableEntity entity) { RequireWrite(); await TableService().GetTableClient(table).AddEntityAsync(entity); }
    public async Task UpdateEntityAsync(string table, TableEntity entity, ETag etag) { RequireWrite(); await TableService().GetTableClient(table).UpdateEntityAsync(entity, etag, TableUpdateMode.Replace); }
    public async Task DeleteEntityAsync(string table, TableEntity entity) { RequireWrite(); await TableService().GetTableClient(table).DeleteEntityAsync(entity.PartitionKey, entity.RowKey, entity.ETag); }

    private sealed class EmptyResponse : Response
    {
        public override int Status => 200;
        public override string ReasonPhrase => "OK";
        public override Stream? ContentStream { get; set; }
        public override string ClientRequestId { get; set; } = "";
        public override void Dispose() { }
        protected override bool ContainsHeader(string name) => false;
        protected override IEnumerable<Azure.Core.HttpHeader> EnumerateHeaders() => [];
        protected override bool TryGetHeader(string name, out string value) { value = ""; return false; }
        protected override bool TryGetHeaderValues(string name, out IEnumerable<string> values) { values = []; return false; }
    }
}
