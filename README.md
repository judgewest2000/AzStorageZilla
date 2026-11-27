# AzStorageZilla

A Windows WinUI 3 explorer for Azure Blob Storage and Azure Table Storage, inspired by SBZilla.

Organise storage accounts in colour-coded groups; read-only groups block writes in the app. Add an account using a storage connection string, separate blob and table service SAS URLs, interactive Microsoft Entra sign-in, or DefaultAzureCredential. Entra connections use the standard public Azure storage endpoints. Credentials and SAS URLs are encrypted with Windows DPAPI in `%LOCALAPPDATA%\AzStorageZilla\connections.json`.

Set `AZSTORAGEZILLA_DATA_DIR` before starting the app to use a different directory for its saved connections.

Browse, create and delete containers and tables; upload, download and delete blobs; and browse, add, edit and delete table entities. Table searches accept an Azure Table OData filter. Entity editing uses typed JSON so binary, date and numeric values retain their types. Lists are paged.

Select one or more blobs and choose **Copy to...** to copy them to another container, including in an account in a different subscription. Add both accounts first. The destination container must already exist, and the credentials must have appropriate source read and destination write permissions. Copies stream through this machine as block blobs, preserve metadata and content headers, and never overwrite an existing destination. Versions, snapshots and tags are not copied. Multi-blob copies stop on the first failure; completed copies remain.

Operation dialogs include expandable Azure CLI and Az PowerShell command examples. Examples run in PowerShell, do not include saved credentials, and may require separate authentication. Entity examples contain the entity values. Cross-account copy examples use source SAS URLs and server-side copying, with differences explained in the dialog.

Read-only is enforced by this app, not by Azure: use restricted Azure permissions for a security guarantee. Destructive operations cannot be undone. Interactive authentication requires appropriate Azure data-plane RBAC permissions.

## Install

Download and run `AzStorageZilla-Setup-x64.exe` from the [latest release](https://github.com/judgewest2000/AzStorageZilla/releases/latest). The installer installs for the current Windows user without administrator access. Uninstall it through Windows Settings > Apps; saved connections are kept in `%LOCALAPPDATA%\AzStorageZilla`.

The installer is not code-signed, so Windows SmartScreen may show a warning.

Alternatively, run this PowerShell command to download the installer and verify its GitHub SHA-256 digest before running it:

```powershell
& ([scriptblock]::Create((irm "https://raw.githubusercontent.com/judgewest2000/AzStorageZilla/main/install.ps1")))
```

The release also includes a self-contained zip for portable use. Extract it to a dedicated folder and run `AzStorageZilla.exe`. The About button displays the version, release notes and GitHub link and can check for updates. The app also checks for updates at startup; updates are verified against the release's SHA-256 digest before the installer starts. Updating a portable copy installs the new version per user rather than replacing that copy.

## Build and test

Requires Windows and the .NET 11 SDK.

```powershell
dotnet build src\AzStorageZilla\AzStorageZilla.csproj -p:Platform=x64
dotnet test tests\AzStorageZilla.Tests\AzStorageZilla.Tests.csproj
dotnet run --project src\AzStorageZilla\AzStorageZilla.csproj -p:Platform=x64
```

Integration tests run when `AZSTORAGEZILLA_TEST_SOURCE` and `AZSTORAGEZILLA_TEST_TARGET` contain connection strings for two Azurite accounts. They create and delete test resources in those accounts. Without these variables the integration tests are skipped.

To build the self-contained x64 zip and installer, install Inno Setup 6 and run:

```powershell
.\installer\build-installer.ps1 -Platform x64 -Version 1.0.0
```

The files are written to `publish`. The installer and update service use the matching GitHub release assets.

## License

MIT. See [LICENSE](LICENSE).
