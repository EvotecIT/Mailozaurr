using System.Collections;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mailozaurr.PowerShell;

/// <summary>Converts PowerShell tables, including nested ones, to JSON.</summary>
internal static class HashtableJson {
    // The limit of System.Text.Json. It also ends a table that contains itself.
    private const int MaxDepth = 64;

    /// <exception cref="PSArgumentException">The table is nested too deeply or has a value that JSON can't hold.</exception>
    internal static JsonObject Convert(IDictionary table) => Convert(table, 1);

    private static JsonObject Convert(IDictionary table, int depth) {
        if (depth > MaxDepth) throw TooDeep();
        var json = new JsonObject();
        foreach (DictionaryEntry entry in table) json[entry.Key.ToString()!] = ConvertValue(entry.Value, depth + 1);
        return json;
    }

    private static JsonNode? ConvertValue(object? value, int depth) {
        if (value is PSObject wrapped) {
            if (wrapped.BaseObject is PSCustomObject) return Convert(wrapped.Properties.ToDictionary(property => property.Name, property => property.Value), depth);
            value = wrapped.BaseObject;
        }
        return value switch {
            null => null,
            string text => JsonValue.Create(text),
            bool flag => JsonValue.Create(flag),
            SwitchParameter flag => JsonValue.Create(flag.IsPresent),
            Enum name => JsonValue.Create(name.ToString()),
            double number => JsonValue.Create(number),
            float number => JsonValue.Create(number),
            DateTime time => JsonValue.Create(time),
            DateTimeOffset time => JsonValue.Create(time),
            IDictionary table => Convert(table, depth),
            // PowerShell 7 has its own copy of this type, so the name decides.
            _ when value.GetType().FullName == typeof(JsonElement).FullName => JsonNode.Parse((string)value.GetType().GetMethod(nameof(JsonElement.GetRawText))!.Invoke(value, null)!),
            IEnumerable items => ConvertItems(items, depth),
            IConvertible number when Type.GetTypeCode(value.GetType()) is >= TypeCode.SByte and <= TypeCode.Decimal => JsonValue.Create(number.ToDecimal(CultureInfo.InvariantCulture)),
            char or Uri => JsonValue.Create(value.ToString()),
            IFormattable text => JsonValue.Create(text.ToString(null, CultureInfo.InvariantCulture)),
            _ => throw new PSArgumentException($"A value of type {value.GetType()} can't be sent. Use a table, a list or a simple value.")
        };
    }

    private static JsonArray ConvertItems(IEnumerable items, int depth) {
        if (depth > MaxDepth) throw TooDeep();
        return new JsonArray(items.Cast<object?>().Select(item => ConvertValue(item, depth + 1)).ToArray());
    }

    private static PSArgumentException TooDeep() => new("The table is nested too deeply or contains itself.");
}
