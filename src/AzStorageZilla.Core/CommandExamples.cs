using System.Globalization;
using System.Text;
using Azure.Data.Tables;

namespace AzStorageZilla.Core;

public enum StorageCommand
{
    CreateContainer, DeleteContainer, CreateTable, DeleteTable,
    UploadBlob, DeleteBlob, CopyBlobs,
    InsertEntity, UpdateEntity, DeleteEntity
}

public sealed class BlobCopyExample
{
    public string SourceName { get; init; } = "";
    public string DestinationName { get; init; } = "";
}

public sealed class CommandExampleRequest
{
    public StorageCommand Command { get; init; }
    public string Account { get; init; } = "";
    public string DestinationAccount { get; init; } = "";
    public string Resource { get; init; } = "";
    public string DestinationContainer { get; init; } = "";
    public string Blob { get; init; } = "";
    public string FilePath { get; init; } = "";
    public TableEntity? Entity { get; init; }
    public string ETag { get; init; } = "";
    public IReadOnlyList<BlobCopyExample> Copies { get; init; } = [];
}

public sealed class CommandExampleSet
{
    public required string Note { get; init; }
    public required string AzureCli { get; init; }
    public required string PowerShell { get; init; }
}

public static class CommandExamples
{
    private const string AccountPlaceholder = "<storage-account-name>";
    private const string BlobNote = "Examples run in PowerShell and assume public Azure endpoints, an Azure sign-in and data-plane permissions. They do not use the app's saved credentials.";
    private const string TableNote = "Azure CLI uses Entra sign-in. PowerShell table examples require Az.Storage, AzTable and an account key in $env:AZURE_STORAGE_KEY; do not paste secrets into the commands. Entity examples include property values. Examples assume public Azure endpoints.";

    public static string AccountName(StorageConnection connection)
    {
        var value = connection.Authentication switch
        {
            AuthenticationMode.Interactive or AuthenticationMode.Default => connection.AccountName.Trim(),
            AuthenticationMode.ConnectionString => connection.Secret.Split(';')
                .Select(part => part.Split('=', 2))
                .Where(part => part.Length == 2 && part[0].Trim().Equals("AccountName", StringComparison.OrdinalIgnoreCase))
                .Select(part => part[1].Trim()).FirstOrDefault() ?? "",
            AuthenticationMode.SasEndpoints => AccountFromEndpoint(connection.BlobEndpoint, connection.TableEndpoint),
            _ => ""
        };
        return value.Length is >= 3 and <= 24 && value.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c)) ? value : AccountPlaceholder;
    }

    private static string AccountFromEndpoint(string blob, string table)
    {
        foreach (var endpoint in new[] { blob, table })
        {
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)) continue;
            var parts = uri.Host.Split('.');
            if (parts.Length == 5 && parts[2] == "core" && parts[3] == "windows" && parts[4] == "net"
                && (parts[1] == "blob" || parts[1] == "table")) return parts[0];
        }
        return "";
    }

    private static string Q(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    public static CommandExampleSet Create(CommandExampleRequest r)
    {
        var account = Q(r.Account);
        var resource = Q(r.Resource);
        var blob = Q(r.Blob);
        var file = Q(r.FilePath);
        var cliAuth = $" --account-name {account} --auth-mode login";
        var context = $"$ctx = New-AzStorageContext -StorageAccountName {account} -UseConnectedAccount";
        var tableContext = $"$ctx = New-AzStorageContext -StorageAccountName {account} -StorageAccountKey $env:AZURE_STORAGE_KEY";
        string cli, ps, note;
        switch (r.Command)
        {
            case StorageCommand.CreateContainer:
                cli = $"az storage container create --name {resource}{cliAuth}";
                ps = $"{context}\nNew-AzStorageContainer -Name {resource} -Context $ctx";
                note = BlobNote;
                break;
            case StorageCommand.DeleteContainer:
                cli = $"az storage container delete --name {resource}{cliAuth}";
                ps = $"{context}\nRemove-AzStorageContainer -Name {resource} -Context $ctx";
                note = BlobNote;
                break;
            case StorageCommand.CreateTable:
            case StorageCommand.DeleteTable:
                var create = r.Command == StorageCommand.CreateTable;
                cli = $"az storage table {(create ? "create" : "delete")} --name {resource}{cliAuth}";
                ps = $"{tableContext}\n{(create ? "New" : "Remove")}-AzStorageTable -Name {resource} -Context $ctx";
                note = TableNote;
                break;
            case StorageCommand.UploadBlob:
                cli = $"az storage blob upload --container-name {resource} --name {blob} --file {file} --overwrite false{cliAuth}";
                ps = $"# Unlike the app, this can prompt to overwrite an existing blob.\n{context}\nSet-AzStorageBlobContent -Container {resource} -Blob {blob} -File {file} -Context $ctx";
                note = BlobNote + " The app refuses to overwrite; PowerShell can prompt to overwrite an existing blob.";
                break;
            case StorageCommand.DeleteBlob:
                cli = $"az storage blob delete --container-name {resource} --name {blob} --delete-snapshots include{cliAuth}";
                ps = $"{context}\nRemove-AzStorageBlob -Container {resource} -Blob {blob} -Context $ctx";
                note = BlobNote + " Both delete the base blob and its snapshots; PowerShell may prompt for confirmation.";
                break;
            case StorageCommand.CopyBlobs:
                var destination = Q(r.DestinationContainer);
                var destAccount = Q(r.DestinationAccount);
                var cliLines = new List<string> { "# Starts asynchronous server-side copies; check their status. Source URLs require read SAS tokens." };
                var psLines = new List<string>
                {
                    "# Starts asynchronous server-side copies; check their status. Source URLs require read SAS tokens.",
                    "# Unlike the app, PowerShell can prompt to overwrite existing destination blobs.",
                    $"$ctx = New-AzStorageContext -StorageAccountName {destAccount} -UseConnectedAccount"
                };
                for (var i = 0; i < r.Copies.Count; i++)
                {
                    var item = r.Copies[i];
                    var variable = $"$env:AZSTORAGEZILLA_SOURCE_BLOB_SAS_URL_{i + 1}";
                    cliLines.Add($"# Source {Comment(r.Account)} / {Comment(r.Resource)} / {Comment(item.SourceName)}: set {variable} to its read-SAS URL.");
                    cliLines.Add($"az storage blob copy start --source-uri {variable} --destination-container {destination} --destination-blob {Q(item.DestinationName)} --destination-if-none-match '*' --account-name {destAccount} --auth-mode login");
                    psLines.Add($"# Source {Comment(r.Account)} / {Comment(r.Resource)} / {Comment(item.SourceName)}: set {variable} to its read-SAS URL.");
                    psLines.Add($"Start-AzStorageBlobCopy -AbsoluteUri {variable} -DestContainer {destination} -DestBlob {Q(item.DestinationName)} -DestContext $ctx");
                }
                cli = string.Join("\n", cliLines);
                ps = string.Join("\n", psLines);
                note = BlobNote + " Set each source URL variable to a separately obtained read-SAS URL. These commands start server-side asynchronous copies, unlike the app's client-streamed copy; check copy status. Azure CLI refuses existing destinations. PowerShell can prompt to overwrite and has no equivalent atomic no-overwrite condition here. Metadata, blob type and failure behavior may differ.";
                break;
            case StorageCommand.InsertEntity:
            case StorageCommand.UpdateEntity:
            case StorageCommand.DeleteEntity:
                if (r.Entity is null) throw new ArgumentException("An entity is required.", nameof(r));
                return EntityCommands(r, cliAuth, tableContext, resource);
            default:
                throw new ArgumentOutOfRangeException(nameof(r));
        }
        return new CommandExampleSet { AzureCli = cli, PowerShell = ps, Note = note };
    }

    private static string Comment(string value) => new(value.Select(c => char.IsControl(c) || c is '\u2028' or '\u2029' ? ' ' : c).ToArray());

    private static CommandExampleSet EntityCommands(CommandExampleRequest r, string cliAuth, string tableContext, string resource)
    {
        var entity = r.Entity!;
        var isDelete = r.Command == StorageCommand.DeleteEntity;
        var isInsert = r.Command == StorageCommand.InsertEntity;
        var partition = Q(entity.PartitionKey);
        var row = Q(entity.RowKey);
        var etag = Q(r.ETag);
        var props = entity.Where(p => p.Key is not ("PartitionKey" or "RowKey" or "Timestamp" or "odata.etag") && p.Value is not null).ToList();
        var cliArgs = new List<string> { Q($"PartitionKey={entity.PartitionKey}"), Q($"RowKey={entity.RowKey}") };
        var psProps = new StringBuilder("@{");
        foreach (var prop in props)
        {
            var formatted = FormatValue(prop.Value);
            cliArgs.Add(Q($"{prop.Key}={formatted.Value}"));
            cliArgs.Add(Q($"{prop.Key}@odata.type=Edm.{formatted.Type}"));
            psProps.Append(' ').Append(Q(prop.Key)).Append(" = ").Append(formatted.PowerShell).Append(';');
        }
        psProps.Append(" }");
        var cli = isDelete
            ? $"az storage entity delete --table-name {resource} --partition-key {partition} --row-key {row} --if-match {etag}{cliAuth}"
            : $"az storage entity {(isInsert ? "insert" : "replace")} --table-name {resource} --entity {string.Join(" ", cliArgs)} {(isInsert ? "--if-exists fail" : "--if-match " + etag)}{cliAuth}";
        var table = $"$table = (Get-AzStorageTable -Name {resource} -Context $ctx).CloudTable";
        string action;
        if (isInsert)
            action = $"Add-AzTableRow -Table $table -PartitionKey {partition} -RowKey {row} -Property {psProps}";
        else
        {
            action = $"$entity = [Microsoft.Azure.Cosmos.Table.DynamicTableEntity]::new({partition}, {row})\n$entity.ETag = {etag}";
            if (!isDelete)
                action += $"\n$properties = {psProps}\nforeach ($key in $properties.Keys) {{ $entity.Properties.Add($key, $properties[$key]) }}";
            action += $"\n$table.Execute([Microsoft.Azure.Cosmos.Table.TableOperation]::{(isDelete ? "Delete" : "Replace")}($entity))";
        }
        var note = TableNote + (!isInsert ? " PowerShell uses the .NET table API for the same ETag-conditional operation; Update-AzTableRow would merge/upsert instead of replacing." : "");
        return new CommandExampleSet { AzureCli = cli, PowerShell = $"{tableContext}\n{table}\n{action}", Note = note };
    }

    private sealed class FormattedValue
    {
        public required string Type { get; init; }
        public required string Value { get; init; }
        public required string PowerShell { get; init; }
    }

    private static FormattedValue FormatValue(object value) => value switch
    {
        string text => new() { Type = "String", Value = text, PowerShell = Q(text) },
        bool v => new() { Type = "Boolean", Value = v ? "true" : "false", PowerShell = v ? "$true" : "$false" },
        int v => new() { Type = "Int32", Value = v.ToString(CultureInfo.InvariantCulture), PowerShell = $"[int]{Q(v.ToString(CultureInfo.InvariantCulture))}" },
        long v => new() { Type = "Int64", Value = v.ToString(CultureInfo.InvariantCulture), PowerShell = $"[long]{Q(v.ToString(CultureInfo.InvariantCulture))}" },
        double v => new() { Type = "Double", Value = v.ToString("R", CultureInfo.InvariantCulture), PowerShell = $"[double]::Parse({Q(v.ToString("R", CultureInfo.InvariantCulture))}, [Globalization.CultureInfo]::InvariantCulture)" },
        Guid v => new() { Type = "Guid", Value = v.ToString(), PowerShell = $"[guid]{Q(v.ToString())}" },
        DateTimeOffset v => new() { Type = "DateTime", Value = v.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture), PowerShell = $"[DateTimeOffset]::Parse({Q(v.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture))}, [Globalization.CultureInfo]::InvariantCulture)" },
        DateTime v => FormatValue(new DateTimeOffset(v)),
        byte[] v => new() { Type = "Binary", Value = Convert.ToBase64String(v), PowerShell = $"[Convert]::FromBase64String({Q(Convert.ToBase64String(v))})" },
        _ => throw new FormatException($"Unsupported entity property type: {value.GetType().Name}")
    };
}
