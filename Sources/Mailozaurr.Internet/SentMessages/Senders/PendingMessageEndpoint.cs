namespace Mailozaurr;

/// <summary>Decides where a queued message may be sent together with its API key.</summary>
/// <remarks>
/// Whoever can edit the queue can also change the address in a record. The record can therefore only choose among
/// the servers of the provider and the one the application gave to the sender.
/// </remarks>
internal static class PendingMessageEndpoint {
    internal const string Key = "Endpoint";

    /// <summary>Returns the address in the record, or the default one when it has none, and refuses any other server.</summary>
    /// <exception cref="PendingMessageRefusedException">The address is not one the API key may go to.</exception>
    internal static Uri Resolve(PendingMessageRecord record, Uri defaultEndpoint, Uri? configuredEndpoint, params string[] providerHosts) {
        Uri fallback = configuredEndpoint ?? defaultEndpoint;
        if (!record.ProviderData.TryGetValue(Key, out var value) || string.IsNullOrWhiteSpace(value) || !Uri.TryCreate(value, UriKind.Absolute, out var endpoint)) {
            return fallback;
        }
        bool isProvider = endpoint.Scheme == Uri.UriSchemeHttps && endpoint.IsDefaultPort && providerHosts.Contains(endpoint.Host, StringComparer.OrdinalIgnoreCase);
        bool isConfigured = configuredEndpoint != null && Uri.Compare(endpoint, configuredEndpoint, UriComponents.SchemeAndServer, UriFormat.SafeUnescaped, StringComparison.OrdinalIgnoreCase) == 0;
        return isProvider || isConfigured ? endpoint : throw new PendingMessageRefusedException(
            $"The message was not sent, because its record names the server '{endpoint.Scheme}://{endpoint.Authority}'. " +
            $"The API key only goes to {string.Join(", ", providerHosts)} over HTTPS, or to the endpoint given to the sender. Correct or remove '{Key}' in the record.");
    }

    /// <summary>Checks an endpoint an application gives to a sender. Plain HTTP is only for a server on the same computer.</summary>
    internal static Uri? RequireSecure(Uri? endpoint, string parameterName) =>
        endpoint == null || endpoint.IsAbsoluteUri && (endpoint.Scheme == Uri.UriSchemeHttps || endpoint.Scheme == Uri.UriSchemeHttp && endpoint.IsLoopback)
            ? endpoint
            : throw new ArgumentException("The endpoint must be an absolute HTTPS address, because the API key is sent to it.", parameterName);
}

/// <summary>A queued message was not sent because its record would send a password or key somewhere it must not go. The message stays in the queue.</summary>
internal sealed class PendingMessageRefusedException(string message) : InvalidOperationException(message);
