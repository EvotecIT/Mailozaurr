using System.Collections;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Mailozaurr.PowerShell;

/// <summary>Converts PowerShell tables, including nested ones, to JSON.</summary>
internal static class HashtableJson {
    internal static JsonObject Convert(IDictionary table) {
        var json = new JsonObject();
        foreach (DictionaryEntry entry in table) json[entry.Key.ToString()!] = ConvertValue(entry.Value);
        return json;
    }

    private static JsonNode? ConvertValue(object? value) {
        if (value is PSObject wrapped) value = wrapped.BaseObject;
        return value switch {
            null => null,
            string text => JsonValue.Create(text),
            bool flag => JsonValue.Create(flag),
            SwitchParameter flag => JsonValue.Create(flag.IsPresent),
            int number => JsonValue.Create(number),
            long number => JsonValue.Create(number),
            double number => JsonValue.Create(number),
            IDictionary table => Convert(table),
            IEnumerable items => new JsonArray(items.Cast<object?>().Select(ConvertValue).ToArray()),
            _ => JsonValue.Create(System.Convert.ToString(value, CultureInfo.InvariantCulture))
        };
    }
}
