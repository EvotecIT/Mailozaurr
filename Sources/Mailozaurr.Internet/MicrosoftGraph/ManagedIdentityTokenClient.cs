using Microsoft.Identity.Client;
using Microsoft.Identity.Client.AppConfig;
using System.Threading;

namespace Mailozaurr;

/// <summary>
/// Gets app-only tokens for the managed identity of the Azure resource this process runs on. MSAL speaks the protocol
/// and keeps tokens in memory; this class limits where the requests may go and keeps provider text out of errors.
/// </summary>
internal static class ManagedIdentityTokenClient {
    private const string SupportedPlaces = "Azure virtual machines, App Service, Functions, Container Apps, Automation accounts and Azure Arc-enabled servers";

    // Identity endpoints are local to the machine: a proxy or a redirect would hand the token to someone else.
    private static readonly HttpClientHandler LocalTransport = new() { UseProxy = false, AllowAutoRedirect = false };

    /// <summary>Returns a token for <paramref name="resource"/>, from memory while it is still valid.</summary>
    /// <param name="credential">Credential with <see cref="GraphCredential.UseManagedIdentity"/> set.</param>
    /// <param name="resource">Resource to call, without the <c>/.default</c> suffix.</param>
    /// <param name="cancellationToken">Cancels waiting and HTTP requests.</param>
    /// <param name="timeout">Longest wait for one request. The limit of the environment applies when it is shorter.</param>
    /// <param name="transport">Replaces the network connection.</param>
    /// <exception cref="ManagedIdentityException">No token is available. The message says why and what to do.</exception>
    internal static async Task<GraphAuthorization> GetAuthorizationAsync(GraphCredential credential, string resource,
        CancellationToken cancellationToken = default, TimeSpan? timeout = null, HttpMessageHandler? transport = null) {
        cancellationToken.ThrowIfCancellationRequested();
        ManagedIdentityId identity = GetIdentity(credential);
        ManagedIdentityEndpoint endpoint = ManagedIdentityEndpoint.Detect();
        using var guard = new EndpointGuard(endpoint, transport ?? LocalTransport, timeout);
        using var client = new HttpClient(guard, disposeHandler: false);
        try {
            IManagedIdentityApplication application = ManagedIdentityApplicationBuilder.Create(identity)
                .WithHttpClientFactory(new ClientFactory(client))
                .Build();
            AuthenticationResult result = await application.AcquireTokenForManagedIdentity(resource)
                .ExecuteAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return new GraphAuthorization { AccessToken = result.AccessToken, TokenType = "Bearer", ExpiresOn = result.ExpiresOn };
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            throw new OperationCanceledException("Managed identity sign-in canceled.", cancellationToken);
        } catch (Exception exception) {
            // MSAL puts response bodies and headers in its messages, so nothing from the exception is passed on.
            throw new ManagedIdentityException(Describe(exception, endpoint, guard, credential));
        }
    }

    private static ManagedIdentityId GetIdentity(GraphCredential credential) {
        if (!string.IsNullOrWhiteSpace(credential.ClientSecret) || !string.IsNullOrWhiteSpace(credential.AccessToken) ||
            credential.Certificate != null || credential.CertificateBytes != null ||
            !string.IsNullOrWhiteSpace(credential.CertificateThumbprint) || !string.IsNullOrWhiteSpace(credential.CertificatePath) ||
            !string.IsNullOrWhiteSpace(credential.CertificatePemPath)) {
            throw new ManagedIdentityException("A managed identity needs no client secret, certificate or access token. Remove it, or turn the managed identity off.");
        }
        if (string.IsNullOrWhiteSpace(credential.ClientId)) return ManagedIdentityId.SystemAssigned;
        if (!Guid.TryParse(credential.ClientId.Trim(), out Guid clientId)) {
            throw new ManagedIdentityException("The client ID of a user-assigned managed identity must be a GUID. Leave it empty for the system-assigned identity.");
        }
        return ManagedIdentityId.WithUserAssignedClientId(clientId.ToString("D"));
    }

    private static string Describe(Exception exception, ManagedIdentityEndpoint endpoint, EndpointGuard guard, GraphCredential credential) {
        const string failed = "Managed identity sign-in failed. ";
        if (guard.Refused) return failed + "The request was not sent, because it did not go to the documented identity endpoint.";
        if (exception is MsalServiceException { ErrorCode: MsalError.UserAssignedManagedIdentityNotSupported }) {
            return failed + "This Azure Arc agent did not confirm the user-assigned identity. Update the agent, or leave the client ID empty to use the server's own identity.";
        }
        if (guard.CallerTimeoutPassed) return failed + $"The identity endpoint did not answer within the timeout you set. Use a longer timeout, and check that this runs on {SupportedPlaces}.";
        if (guard.LastStatusCode == null) {
            return endpoint.Kind == ManagedIdentityEndpointKind.VirtualMachine
                ? $"No managed identity is available here. It works on {SupportedPlaces}. Anywhere else, sign in with a client ID, tenant ID and a client secret or certificate."
                : failed + "The identity endpoint of this environment did not answer. Try again, and check that the identity service is running.";
        }
        int status = guard.LastStatusCode.Value;
        if ((endpoint.Kind == ManagedIdentityEndpointKind.AzureArc || guard.UsedArcAgent) && (status == 401 || status == 403)) {
            return failed + "Azure Arc did not accept this account. Run as an administrator or a member of 'Hybrid agent extension applications' on Windows, or as a member of the 'himds' group on Linux.";
        }
        if (status == 200) return failed + "The identity endpoint returned an answer without a usable token.";
        string code = status.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (status == 400 || status == 404) {
            return failed + (string.IsNullOrWhiteSpace(credential.ClientId)
                ? $"Turn on the system-assigned identity for this resource in Azure, or give the client ID of a user-assigned identity (HTTP {code})."
                : $"Check that the user-assigned identity with this client ID is assigned to this resource in Azure (HTTP {code}).");
        }
        return failed + $"The identity endpoint returned HTTP {code}.";
    }

    private sealed class ClientFactory(HttpClient client) : IMsalHttpClientFactory {
        public HttpClient GetHttpClient() => client;
    }

    // Lets a request through only to the endpoint of the detected environment, whatever MSAL computed.
    private sealed class EndpointGuard : HttpMessageHandler {
        private readonly ManagedIdentityEndpoint _endpoint;
        private readonly HttpMessageInvoker _transport;
        private readonly TimeSpan _timeout;

        internal EndpointGuard(ManagedIdentityEndpoint endpoint, HttpMessageHandler transport, TimeSpan? timeout) {
            _endpoint = endpoint;
            // An infinite HttpClient timeout is negative.
            _timeout = timeout is { } limit && limit > TimeSpan.Zero && limit < endpoint.Timeout ? limit : endpoint.Timeout;
            _transport = new HttpMessageInvoker(transport, disposeHandler: false);
        }

        internal int? LastStatusCode { get; private set; }
        internal bool Refused { get; private set; }
        internal bool UsedArcAgent { get; private set; }
        internal bool CallerTimeoutPassed { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            if (!_endpoint.Accepts(request.RequestUri)) {
                Refused = true;
                throw new HttpRequestException("Unexpected identity endpoint.");
            }
            // Azure Automation requires this header; the other environments ignore it.
            if (!request.Headers.Contains("Metadata")) request.Headers.TryAddWithoutValidation("Metadata", "true");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_timeout);
            try {
                HttpResponseMessage response = await _transport.SendAsync(request, timeout.Token).ConfigureAwait(false);
                LastStatusCode = (int)response.StatusCode;
                UsedArcAgent = _endpoint.Kind != ManagedIdentityEndpointKind.AppService && request.RequestUri!.IsLoopback;
                return response;
            } catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
                CallerTimeoutPassed = _timeout < _endpoint.Timeout;
                // MSAL repeats a timeout but not a failed connection. Outside Azure nothing will ever answer.
                throw new HttpRequestException("The identity endpoint did not answer.");
            }
        }
    }
}

/// <summary>Reports why a managed identity can't be used. The message never holds provider text.</summary>
internal sealed class ManagedIdentityException(string message) : InvalidOperationException(message);
