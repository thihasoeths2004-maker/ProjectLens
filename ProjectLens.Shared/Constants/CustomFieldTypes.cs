using System.Globalization;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Shared.Constants;

public static class CustomFieldTypes
{
    public sealed class ValidationException(string message) : InvalidOperationException(message);
    public const string Text = "Text";
    public const string Number = "Number";
    public const string Date = "Date";
    public const string Boolean = "Boolean";
    public static IReadOnlyList<string> Supported { get; } = Array.AsReadOnly(new[] { Text, Number, Date, Boolean });

    // Accept existing definitions without rewriting their stored values.
    public static string Normalize(string? type) => type?.Trim().ToLowerInvariant() switch
    {
        null or "" or "text" or "string" => Text,
        "number" or "integer" or "int" or "decimal" or "double" or "float" => Number,
        "date" or "datetime" => Date,
        "boolean" or "bool" => Boolean,
        _ => type.Trim()
    };

    public static bool IsSupported(string? type) => Supported.Contains(Normalize(type));
    public static bool HasLegacyTime(string? type) => string.Equals(type?.Trim(), "DateTime", StringComparison.OrdinalIgnoreCase);

    public static bool TryParse(string? type, string? value, out object? parsed)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(value)) return true;
        switch (Normalize(type))
        {
            case Text:
                parsed = value;
                return true;
            case Number:
                if (!decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return false;
                parsed = number;
                return true;
            case Date:
                if (!DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date)) return false;
                parsed = HasLegacyTime(type) ? date : date.Date;
                return true;
            case Boolean:
                if (!bool.TryParse(value.Trim(), out var boolean)) return false;
                parsed = boolean;
                return true;
            default:
                return false;
        }
    }

    public static bool TryNormalize(string? type, string? value, out string normalized)
    {
        normalized = value ?? string.Empty;
        if (!TryParse(type, value, out var parsed)) return false;
        normalized = parsed switch
        {
            null => string.Empty,
            decimal number => number.ToString(CultureInfo.InvariantCulture),
            DateTime date => date.ToString(HasLegacyTime(type) ? "O" : "yyyy-MM-dd", CultureInfo.InvariantCulture),
            bool boolean => boolean ? "true" : "false",
            _ => value ?? string.Empty
        };
        return true;
    }

    public static Dictionary<int, string> NormalizeValues(IEnumerable<WBSPhaseCustomColumnDto> fields,
        IReadOnlyDictionary<int, string?> values)
    {
        var definitions = fields.ToDictionary(field => field.Id);
        if (values.Keys.Any(id => !definitions.ContainsKey(id)))
            throw new ValidationException("A custom field does not belong to the selected task phases. Refresh and try again.");
        var normalized = new Dictionary<int, string>();
        foreach (var field in definitions.Values)
        {
            values.TryGetValue(field.Id, out var value);
            if (field.IsRequired && string.IsNullOrWhiteSpace(value))
                throw new ValidationException($"{field.FieldName} is required.");
            if (!TryNormalize(field.DataType, value, out var stored))
                throw new ValidationException($"{field.FieldName} must contain a valid {Normalize(field.DataType)} value.");
            normalized[field.Id] = stored;
        }
        return normalized;
    }
}
