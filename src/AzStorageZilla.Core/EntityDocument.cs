using System.Globalization;
using System.Text.Json;
using Azure.Data.Tables;

namespace AzStorageZilla.Core;

public sealed class EntityDocument
{
    public string PartitionKey { get; set; } = "";
    public string RowKey { get; set; } = "";
    public List<EntityProperty> Properties { get; set; } = [];

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public static string Serialize(TableEntity entity)
    {
        var document = new EntityDocument { PartitionKey = entity.PartitionKey, RowKey = entity.RowKey };
        foreach (var property in entity)
        {
            if (property.Key is "PartitionKey" or "RowKey" or "Timestamp" or "odata.etag" || property.Value is null) continue;
            var value = property.Value;
            document.Properties.Add(new EntityProperty
            {
                Name = property.Key,
                Type = value switch
                {
                    string => "String", bool => "Boolean", int => "Int32", long => "Int64",
                    double => "Double", Guid => "Guid", DateTimeOffset or DateTime => "DateTime",
                    byte[] => "Binary", _ => throw new InvalidOperationException($"Unsupported type for {property.Key}: {value.GetType().Name}")
                },
                Value = value switch
                {
                    byte[] bytes => Convert.ToBase64String(bytes),
                    DateTimeOffset date => date.ToString("O", CultureInfo.InvariantCulture),
                    DateTime date => date.ToString("O", CultureInfo.InvariantCulture),
                    IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                    _ => value.ToString()!
                }
            });
        }
        return JsonSerializer.Serialize(document, Options);
    }

    public static TableEntity Parse(string json)
    {
        var document = JsonSerializer.Deserialize<EntityDocument>(json, Options) ?? throw new FormatException("Entity JSON is empty.");
        if (document.PartitionKey is null || document.RowKey is null || document.Properties is null)
            throw new FormatException("PartitionKey, RowKey and Properties are required.");
        var entity = new TableEntity(document.PartitionKey, document.RowKey);
        foreach (var property in document.Properties)
        {
            if (property is null || string.IsNullOrWhiteSpace(property.Name) || property.Value is null)
                throw new FormatException("Every property needs a name, type and value.");
            if (property.Name is "PartitionKey" or "RowKey" or "Timestamp" or "odata.etag" || entity.ContainsKey(property.Name))
                throw new FormatException($"Duplicate or reserved property name: {property.Name}");
            entity[property.Name] = property.Type switch
            {
                "String" => property.Value,
                "Boolean" => bool.Parse(property.Value),
                "Int32" => int.Parse(property.Value, CultureInfo.InvariantCulture),
                "Int64" => long.Parse(property.Value, CultureInfo.InvariantCulture),
                "Double" => double.Parse(property.Value, CultureInfo.InvariantCulture),
                "Guid" => Guid.Parse(property.Value),
                "DateTime" => DateTimeOffset.Parse(property.Value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                "Binary" => Convert.FromBase64String(property.Value),
                _ => throw new FormatException($"Unknown type for {property.Name}: {property.Type}")
            };
        }
        return entity;
    }
}

public sealed class EntityProperty
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "String";
    public string Value { get; set; } = "";
}
