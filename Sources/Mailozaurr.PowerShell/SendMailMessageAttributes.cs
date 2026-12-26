using System.Collections;
using System.Management.Automation;
using System.Management.Automation.Language;
using System.Text;

namespace Mailozaurr.PowerShell;

/// <summary>Accepts System.Net.Mail enumeration values and several names in one string, such as 'OnSuccess, OnFailure'.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
internal sealed class NetMailEnumAttribute : ArgumentTransformationAttribute {
    /// <inheritdoc />
    public override object Transform(EngineIntrinsics engineIntrinsics, object inputData) {
        object? input = Unwrap(inputData);
        object?[] values = (input is IList list ? list.Cast<object?>().Select(Unwrap) : new[] { input }).SelectMany(value => {
            string? names = value as string ?? (value is System.Net.Mail.MailPriority or System.Net.Mail.DeliveryNotificationOptions ? value.ToString() : null);
            return names == null || names.IndexOf(',') < 0 && value is string ? new[] { value } : names.Split(',').Select(name => (object?)name.Trim());
        }).ToArray();
        return values.Length == 1 ? values[0]! : values;
    }

    internal static object? Unwrap(object? value) => value is PSObject wrapped ? wrapped.BaseObject : value;
}

/// <summary>Accepts the encodings of Send-MailMessage: a known name, a code page name or number, or an Encoding object.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
internal sealed class MailEncodingAttribute : ArgumentTransformationAttribute, IArgumentCompleter {
    private static readonly string[] Names = {
        "ASCII", "ANSI", "BigEndianUnicode", "BigEndianUTF32", "Default", "OEM", "String", "Unicode", "Unknown", "UTF7", "UTF8", "UTF8BOM", "UTF8NoBOM", "UTF32"
    };

    /// <inheritdoc />
    public override object Transform(EngineIntrinsics engineIntrinsics, object inputData) {
        object? input = NetMailEnumAttribute.Unwrap(inputData);
        if (input is Encoding encoding) return encoding.WebName;
        string name = input?.ToString() ?? string.Empty;
        if (name.Length == 0 || Names.Contains(name, StringComparer.OrdinalIgnoreCase)) return name;
        try {
            return (int.TryParse(name, out int codePage) ? Encoding.GetEncoding(codePage) : Encoding.GetEncoding(name)).WebName;
        } catch (Exception exception) when (exception is ArgumentException or NotSupportedException) {
            throw new ArgumentTransformationMetadataException($"'{name}' is not a known encoding. Leave -Encoding out; messages are sent in UTF-8.");
        }
    }

    /// <inheritdoc />
    public IEnumerable<CompletionResult> CompleteArgument(string commandName, string parameterName, string wordToComplete, CommandAst commandAst, IDictionary fakeBoundParameters) =>
        Names.Where(name => name.StartsWith(wordToComplete ?? string.Empty, StringComparison.OrdinalIgnoreCase)).Select(name => new CompletionResult(name));
}
