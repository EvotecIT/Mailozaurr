using System.Management.Automation;
using System.Net;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>What a repeated request can do when the first one had succeeded and only its answer was lost.</summary>
internal enum GraphRepeat {
    /// <summary>Nothing: it reads, or it sets the same values again.</summary>
    Safe,

    /// <summary>Nothing: it deletes something that is gone then, which the answer 404 says.</summary>
    Deletion,

    /// <summary>It can create, move or send something twice, so it is only repeated when Microsoft Graph didn't take it.</summary>
    OnlyIfRefused
}

/// <summary>Runs the requests of Graph commands with -RetryCount and -RetryDelayMilliseconds.</summary>
internal static class GraphCommandRetry {
    /// <summary>Signs in and runs a request. Failures are written as a warning, and the last one also as an error.</summary>
    /// <param name="command">Command that writes the outcome.</param>
    /// <param name="credential">Credential of the connection.</param>
    /// <param name="repeat">What a repeated request can do.</param>
    /// <param name="retryCount">Times to repeat.</param>
    /// <param name="retryDelayMilliseconds">Shortest wait before repeating.</param>
    /// <param name="request">Request. It gets a credential with the token from this sign-in, for a single request that needs no sign-in of its own. Reading several pages can outlast that token and takes the credential of the connection instead.</param>
    /// <param name="target">Object named in the error.</param>
    /// <returns>False when the request failed.</returns>
    internal static async Task<bool> TryRequestAsync(this AsyncPSCmdlet command, GraphCredential credential, GraphRepeat repeat,
        int retryCount, int retryDelayMilliseconds, Func<GraphCredential, Task> request, object? target = null) {
        string name = command.MyInvocation.MyCommand.Name;
        bool canBeDone = false;
        for (int attempts = 0; ; attempts++) {
            bool requested = false;
            try {
                // A failed sign-in is always safe to repeat.
                string token = await MicrosoftGraphUtils.ConnectGraphAsync(credential, command.CancelToken);
                requested = true;
                await request(new GraphCredential { Cloud = credential.Cloud, DirectoryId = credential.DirectoryId, AccessToken = token });
                return true;
            } catch (GraphApiException ex) when (requested && repeat == GraphRepeat.Deletion && canBeDone && ex.StatusCode == HttpStatusCode.NotFound) {
                command.WriteVerbose($"{name} - It is gone, so an earlier request without an answer had deleted it.");
                return true;
            } catch (Exception ex) when (ex is not PipelineStoppedException && !command.CancelToken.IsCancellationRequested) {
                command.WriteWarning($"{name} - {ex.Message}");
                bool repeatable = requested && repeat == GraphRepeat.OnlyIfRefused ? GraphRetryHelper.IsRetryableSendRejection(ex) : GraphRetryHelper.IsTransient(ex);
                if (!repeatable || attempts >= retryCount || GraphRetryHelper.AsksToWaitTooLong(ex)) {
                    command.WriteError(new ErrorRecord(ex, ex is GraphApiException ? "GraphApiError" : "GraphError", ErrorCategory.InvalidOperation, target));
                    return false;
                }
                canBeDone |= requested && !GraphRetryHelper.IsUnsubmittedSend(ex);
                TimeSpan delay = GraphRetryHelper.GetRetryDelay(ex, retryDelayMilliseconds);
                if (delay > TimeSpan.Zero) await Task.Delay(delay, command.CancelToken);
            }
        }
    }
}
