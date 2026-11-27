using Azure.Data.Tables;
using AzStorageZilla.Core;

namespace AzStorageZilla.Tests;

public sealed class CommandExampleTests
{
    [Fact]
    public void AccountNamesNeverExposeConnectionStringsOrSasTokens()
    {
        var connection = new StorageConnection { Secret = "AccountName=myaccount;AccountKey=secret-key;BlobEndpoint=https://myaccount.blob.core.windows.net/" };
        var sas = new StorageConnection { Authentication = AuthenticationMode.SasEndpoints, BlobEndpoint = "https://myaccount.blob.core.windows.net/?sig=secret-token" };
        Assert.Equal("myaccount", CommandExamples.AccountName(connection));
        Assert.Equal("myaccount", CommandExamples.AccountName(sas));
        Assert.Equal("<storage-account-name>", CommandExamples.AccountName(new StorageConnection { Secret = "AccountKey=secret-key" }));
        var preview = CommandExamples.Create(new CommandExampleRequest
        {
            Command = StorageCommand.DeleteContainer, Account = CommandExamples.AccountName(connection), Resource = "container"
        });
        Assert.DoesNotContain("secret", preview.AzureCli);
        Assert.DoesNotContain("secret", preview.PowerShell);
    }

    [Fact]
    public void UploadAndCopyExamplesQuoteArgumentsAndProtectDestinations()
    {
        var upload = CommandExamples.Create(new CommandExampleRequest
        {
            Command = StorageCommand.UploadBlob, Account = "myaccount", Resource = "container",
            Blob = "o'brien.txt", FilePath = @"C:\files\o'brien.txt"
        });
        Assert.Contains("'o''brien.txt'", upload.AzureCli);
        Assert.Contains("'C:\\files\\o''brien.txt'", upload.PowerShell);
        Assert.Contains("--overwrite false", upload.AzureCli);
        var copy = CommandExamples.Create(new CommandExampleRequest
        {
            Command = StorageCommand.CopyBlobs, Account = "sourceacct", DestinationAccount = "targetacct", Resource = "source",
            DestinationContainer = "target", Copies = [new BlobCopyExample { SourceName = "line\nRemove-Item C:\\", DestinationName = "result" }]
        });
        Assert.Contains("--destination-if-none-match '*'", copy.AzureCli);
        Assert.Contains("AZSTORAGEZILLA_SOURCE_BLOB_SAS_URL_1", copy.AzureCli);
        Assert.DoesNotContain("\nRemove-Item", copy.AzureCli);
        Assert.Contains("PowerShell can prompt to overwrite", copy.Note);
    }

    [Fact]
    public void EntityUpdateAndDeleteExamplesPreserveTypesAndEtag()
    {
        var entity = new TableEntity("p'1", "r") { ["Count"] = 42L, ["Enabled"] = true, ["Text"] = "o'brien" };
        var request = new CommandExampleRequest { Command = StorageCommand.UpdateEntity, Account = "account", Resource = "mytable", Entity = entity, ETag = "W/\"123\"" };
        var update = CommandExamples.Create(request);
        Assert.Contains("'PartitionKey=p''1'", update.AzureCli);
        Assert.Contains("'Count@odata.type=Edm.Int64'", update.AzureCli);
        Assert.Contains("'Enabled@odata.type=Edm.Boolean'", update.AzureCli);
        Assert.Contains("--if-match 'W/\"123\"'", update.AzureCli);
        Assert.Contains("TableOperation]::Replace($entity)", update.PowerShell);
        Assert.Contains("$entity.ETag = 'W/\"123\"'", update.PowerShell);
        Assert.Contains("'Text' = 'o''brien'", update.PowerShell);
        var delete = CommandExamples.Create(new CommandExampleRequest
        {
            Command = StorageCommand.DeleteEntity, Account = "account", Resource = "mytable", Entity = entity, ETag = "W/\"123\""
        });
        Assert.Contains("--if-match 'W/\"123\"'", delete.AzureCli);
        Assert.Contains("TableOperation]::Delete($entity)", delete.PowerShell);
    }
}
