using System.Globalization;

namespace Mailozaurr;

/// <summary>
/// Describes a rejected client-credentials token request using only the OAuth error name and Entra error
/// codes, never the provider's description, trace identifiers or the request.
/// </summary>
internal static class GraphAuthenticationError {
    private const int MaxErrorCodes = 3;
    private const int MaxBodyLength = 16 * 1024;

    private static readonly HashSet<string> KnownErrors = new(StringComparer.Ordinal) {
        "invalid_request", "invalid_client", "invalid_grant", "unauthorized_client", "unsupported_grant_type",
        "invalid_scope", "invalid_resource", "access_denied", "consent_required", "interaction_required",
        "temporarily_unavailable"
    };

    private static readonly Dictionary<long, string> KnownCodes = new() {
        [7000222] = "the client secret has expired",
        [7000215] = "the client secret is not valid",
        [700016] = "the application was not found in the tenant",
        [7000112] = "the application is disabled",
        [90002] = "the tenant was not found",
        [900023] = "the tenant identifier is not valid",
        [500011] = "the resource was not found in the tenant",
        [53003] = "access was blocked by Conditional Access"
    };


    /// <summary>Builds the safe failure message from a token endpoint error response.</summary>
    internal static string Describe(string? responseBody) {
        if (string.IsNullOrWhiteSpace(responseBody) || responseBody!.Length > MaxBodyLength) {
            return MicrosoftGraphUtils.AuthenticationFailure;
        }
        string? error = null;
        var codes = new List<string>();
        try {
            using JsonDocument document = JsonDocument.Parse(responseBody);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return MicrosoftGraphUtils.AuthenticationFailure;
            if (root.TryGetProperty("error", out JsonElement errorElement) && errorElement.ValueKind == JsonValueKind.String &&
                KnownErrors.Contains(errorElement.GetString() ?? string.Empty)) {
                error = errorElement.GetString();
            }
            if (root.TryGetProperty("error_codes", out JsonElement codesElement) && codesElement.ValueKind == JsonValueKind.Array) {
                foreach (JsonElement code in codesElement.EnumerateArray()) {
                    if (codes.Count == MaxErrorCodes) break;
                    if (code.ValueKind != JsonValueKind.Number || !code.TryGetInt64(out long value) || value <= 0) continue;
                    codes.Add(KnownCodes.TryGetValue(value, out string? hint)
                        ? $"AADSTS{value.ToString(CultureInfo.InvariantCulture)}, {hint}"
                        : $"AADSTS{value.ToString(CultureInfo.InvariantCulture)}");
                }
            }
        } catch (JsonException) {
            return MicrosoftGraphUtils.AuthenticationFailure;
        }

        if (error == null && codes.Count == 0) return MicrosoftGraphUtils.AuthenticationFailure;
        string prefix = MicrosoftGraphUtils.AuthenticationFailure.TrimEnd('.');
        string detail = codes.Count == 0 ? string.Empty : $" ({string.Join("; ", codes)})";
        return error == null ? $"{prefix}{detail}." : $"{prefix}: {error}{detail}.";
    }
}
