using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Runtime.Versioning;

namespace AzStorageZilla.Core;

public enum AuthenticationMode { ConnectionString, SasEndpoints, Interactive, Default }

public sealed class ConnectionGroup
{
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#2EA043";
    public bool IsReadOnly { get; set; }
    public List<StorageConnection> Connections { get; set; } = [];
    public override string ToString() => IsReadOnly && !Name.Contains("read-only", StringComparison.OrdinalIgnoreCase) ? $"{Name} (read-only)" : Name;
}

[SupportedOSPlatform("windows")]
public sealed class StorageConnection
{
    public string Name { get; set; } = "";
    public AuthenticationMode Authentication { get; set; }
    public string AccountName { get; set; } = "";
    [JsonIgnore] public string Secret { get; set; } = "";
    [JsonIgnore] public string BlobEndpoint { get; set; } = "";
    [JsonIgnore] public string TableEndpoint { get; set; } = "";

    public string ProtectedSecret { get => Protect(Secret); set => Secret = Unprotect(value); }
    public string ProtectedBlobEndpoint { get => Protect(BlobEndpoint); set => BlobEndpoint = Unprotect(value); }
    public string ProtectedTableEndpoint { get => Protect(TableEndpoint); set => TableEndpoint = Unprotect(value); }
    public override string ToString() => Name;

    private static string Protect(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(bytes);
    }

    private static string Unprotect(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var bytes = ProtectedData.Unprotect(Convert.FromBase64String(value), null, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(bytes);
    }
}

[SupportedOSPlatform("windows")]
public sealed class ConnectionStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };
    private readonly string _path;
    public ConnectionStore(string? directory = null) =>
        _path = Path.Combine(directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AzStorageZilla"), "connections.json");

    public List<ConnectionGroup> Load()
    {
        if (!File.Exists(_path))
            return [new() { Name = "Production", Color = "#C42B1C" }, new() { Name = "Develop" }, new() { Name = "Read-only", Color = "#2575D6", IsReadOnly = true }];
        return JsonSerializer.Deserialize<List<ConnectionGroup>>(File.ReadAllText(_path), Options)
            ?? throw new InvalidDataException("Connections file contains no groups.");
    }

    public void Save(List<ConnectionGroup> groups)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(groups, Options));
        File.Move(temp, _path, true);
    }
}
