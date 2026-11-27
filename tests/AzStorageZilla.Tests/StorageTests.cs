using System.Text.Json.Nodes;
using Azure;
using Azure.Data.Tables;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using AzStorageZilla.Core;

namespace AzStorageZilla.Tests;

public sealed class StorageTests
{
    [Fact]
    public void EntityDocumentRoundTripsTypes()
    {
        var date = DateTimeOffset.Parse("2025-01-02T03:04:05Z");
        var id = Guid.NewGuid();
        var entity = new TableEntity("partition", "row")
        {
            ["Text"] = "hello", ["Flag"] = true, ["Number"] = 123, ["Big"] = long.MaxValue,
            ["Decimal"] = 1.25, ["Id"] = id, ["When"] = date, ["Bytes"] = new byte[] { 0, 1, 255 }
        };
        var result = EntityDocument.Parse(EntityDocument.Serialize(entity));
        Assert.Equal(entity.PartitionKey, result.PartitionKey);
        Assert.Equal(entity.RowKey, result.RowKey);
        foreach (var key in new[] { "Text", "Flag", "Number", "Big", "Decimal", "Id", "When", "Bytes" })
            Assert.Equal(entity[key], result[key]);
    }

    [Fact]
    public void EntityDocumentRejectsReservedAndUnknownProperties()
    {
        Assert.Throws<FormatException>(() => EntityDocument.Parse("""{"PartitionKey":"p","RowKey":"r","Properties":[{"Name":"RowKey","Type":"String","Value":"x"}]}"""));
        Assert.Throws<FormatException>(() => EntityDocument.Parse("""{"PartitionKey":"p","RowKey":"r","Properties":[{"Name":"x","Type":"Unknown","Value":"x"}]}"""));
    }

    [Fact]
    public async Task ReadOnlyGroupRejectsAllMutationsBeforeConnecting()
    {
        var operations = new StorageOperations(new ConnectionGroup { IsReadOnly = true }, new StorageConnection());
        var source = new StorageOperations(new ConnectionGroup(), new StorageConnection());
        await Assert.ThrowsAsync<InvalidOperationException>(() => operations.CreateContainerAsync("test"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => operations.DeleteContainerAsync("test"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => operations.UploadAsync("test", "blob", "missing", false));
        await Assert.ThrowsAsync<InvalidOperationException>(() => operations.DeleteBlobAsync("test", "blob"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => operations.CreateTableAsync("test"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => operations.DeleteTableAsync("test"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => operations.AddEntityAsync("test", new TableEntity("p", "r")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => operations.UpdateEntityAsync("test", new TableEntity("p", "r"), ETag.All));
        await Assert.ThrowsAsync<InvalidOperationException>(() => operations.DeleteEntityAsync("test", new TableEntity("p", "r")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => source.CopyBlobToAsync("source", "blob", operations, "destination", "blob"));
    }

    [Fact]
    public void ConnectionStoreEncryptsSecretsAndDoesNotHideDecryptionErrors()
    {
        var root = Path.Combine(Path.GetTempPath(), "AzStorageZilla-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ConnectionStore(root);
            store.Save([new ConnectionGroup { Name = "group", Connections = [new StorageConnection { Name = "account", Secret = "private-key", BlobEndpoint = "https://example.test/?sig=private" }] }]);
            var text = File.ReadAllText(Path.Combine(root, "connections.json"));
            Assert.DoesNotContain("private", text);
            var connection = store.Load()[0].Connections[0];
            Assert.Equal("private-key", connection.Secret);
            Assert.Equal("https://example.test/?sig=private", connection.BlobEndpoint);
            var json = JsonNode.Parse(text)!;
            json[0]!["Connections"]![0]!["ProtectedSecret"] = "invalid";
            File.WriteAllText(Path.Combine(root, "connections.json"), json.ToJsonString());
            Assert.ThrowsAny<Exception>(() => store.Load());
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [AzuriteFact]
    public async Task CopiesAcrossAccountsWithoutOverwritingAndPreservesProperties()
    {
        var sourceConnection = Environment.GetEnvironmentVariable("AZSTORAGEZILLA_TEST_SOURCE")!;
        var targetConnection = Environment.GetEnvironmentVariable("AZSTORAGEZILLA_TEST_TARGET")!;
        var sourceService = new BlobServiceClient(sourceConnection);
        var targetService = new BlobServiceClient(targetConnection);
        var container = "test" + Guid.NewGuid().ToString("N");
        await sourceService.CreateBlobContainerAsync(container);
        await targetService.CreateBlobContainerAsync(container);
        try
        {
            var sourceBlob = sourceService.GetBlobContainerClient(container).GetBlobClient("folder/blob.txt");
            await sourceBlob.UploadAsync(BinaryData.FromString("source content"), new BlobUploadOptions
            {
                HttpHeaders = new BlobHttpHeaders { ContentType = "text/plain", CacheControl = "no-cache" },
                Metadata = new Dictionary<string, string> { ["origin"] = "source" }
            });
            var source = new StorageOperations(new ConnectionGroup { IsReadOnly = true }, new StorageConnection { Secret = sourceConnection });
            var target = new StorageOperations(new ConnectionGroup(), new StorageConnection { Secret = targetConnection });
            await source.CopyBlobToAsync(container, "folder/blob.txt", target, container, "copied/blob.txt");
            var resultBlob = targetService.GetBlobContainerClient(container).GetBlobClient("copied/blob.txt");
            Assert.Equal("source content", (await resultBlob.DownloadContentAsync()).Value.Content.ToString());
            var properties = (await resultBlob.GetPropertiesAsync()).Value;
            Assert.Equal("text/plain", properties.ContentType);
            Assert.Equal("no-cache", properties.CacheControl);
            Assert.Equal("source", properties.Metadata["origin"]);
            await resultBlob.UploadAsync(BinaryData.FromString("existing content"), overwrite: true);
            await Assert.ThrowsAsync<RequestFailedException>(() => source.CopyBlobToAsync(container, "folder/blob.txt", target, container, "copied/blob.txt"));
            Assert.Equal("existing content", (await resultBlob.DownloadContentAsync()).Value.Content.ToString());
            Assert.Single((await source.BlobsAsync(container)).Values);
        }
        finally
        {
            await sourceService.DeleteBlobContainerAsync(container);
            await targetService.DeleteBlobContainerAsync(container);
        }
    }

    [AzuriteFact]
    public async Task ManagesTableEntitiesWithOptimisticConcurrency()
    {
        var connection = Environment.GetEnvironmentVariable("AZSTORAGEZILLA_TEST_SOURCE")!;
        var name = "test" + Guid.NewGuid().ToString("N");
        var operations = new StorageOperations(new ConnectionGroup(), new StorageConnection { Secret = connection });
        await operations.CreateTableAsync(name);
        try
        {
            await operations.AddEntityAsync(name, new TableEntity("p", "r") { ["Count"] = 1 });
            var entity = Assert.Single((await operations.EntitiesAsync(name, "PartitionKey eq 'p'")).Values);
            var staleEtag = entity.ETag;
            entity["Count"] = 2;
            await operations.UpdateEntityAsync(name, entity, entity.ETag);
            await Assert.ThrowsAsync<RequestFailedException>(() => operations.UpdateEntityAsync(name, entity, staleEtag));
            var updated = Assert.Single((await operations.EntitiesAsync(name, null)).Values);
            Assert.Equal(2, updated.GetInt32("Count"));
            await operations.DeleteEntityAsync(name, updated);
            Assert.Empty((await operations.EntitiesAsync(name, null)).Values);
        }
        finally { await operations.DeleteTableAsync(name); }
    }

    [AzuriteFact]
    public async Task ListsAllBlobPages()
    {
        var connection = Environment.GetEnvironmentVariable("AZSTORAGEZILLA_TEST_SOURCE")!;
        var service = new BlobServiceClient(connection);
        var name = "test" + Guid.NewGuid().ToString("N");
        var container = await service.CreateBlobContainerAsync(name);
        try
        {
            for (var i = 0; i < 101; i++)
                await container.Value.GetBlobClient($"blob-{i:D3}").UploadAsync(BinaryData.FromString("x"));
            var operations = new StorageOperations(new ConnectionGroup(), new StorageConnection { Secret = connection });
            var first = await operations.BlobsAsync(name);
            Assert.Equal(100, first.Values.Count);
            Assert.NotNull(first.ContinuationToken);
            var second = await operations.BlobsAsync(name, first.ContinuationToken);
            Assert.Single(second.Values);
            Assert.True(string.IsNullOrEmpty(second.ContinuationToken));
        }
        finally { await service.DeleteBlobContainerAsync(name); }
    }
}

public sealed class AzuriteFactAttribute : FactAttribute
{
    public AzuriteFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AZSTORAGEZILLA_TEST_SOURCE")) ||
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AZSTORAGEZILLA_TEST_TARGET")))
            Skip = "Set AZSTORAGEZILLA_TEST_SOURCE and AZSTORAGEZILLA_TEST_TARGET to two Azurite account connection strings.";
    }
}
