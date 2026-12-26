using System.Management.Automation;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// <para type="synopsis">Reads the automatic replies (out of office) of a mailbox via Microsoft Graph.</para>
/// </summary>
/// <remarks>
/// <para type="description">The <c>Get-GraphAutomaticReply</c> cmdlet returns whether a mailbox answers by itself, the schedule, the replies to senders inside and outside the organization, and which outside senders get one. Start and End are in UTC; use their LocalDateTime property for the time of this computer.</para>
/// <para type="description">The app registration needs the Microsoft Graph permission MailboxSettings.Read.</para>
/// </remarks>
/// <example>
///   <summary>Show the out of office of a mailbox</summary>
///   <code>$connection = Connect-EmailGraph -ClientId "id" -DirectoryId "tenant" -ClientSecretSecretName "graph-client-secret"
/// Get-GraphAutomaticReply -Connection $connection -UserPrincipalName "anna@contoso.com"</code>
/// </example>
[Cmdlet(VerbsCommon.Get, "GraphAutomaticReply")]
[OutputType(typeof(GraphAutomaticReplies))]
public sealed class CmdletGetGraphAutomaticReply : AsyncPSCmdlet {
    /// <summary>
    /// <para type="description">User principal name of the mailbox.</para>
    /// </summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNullOrEmpty]
    public string? UserPrincipalName { get; set; }

    /// <summary>
    /// <para type="description">Graph connection from Connect-EmailGraph. Without it, the command uses the last one.</para>
    /// </summary>
    [Parameter(ValueFromPipeline = true)]
    [ValidateNotNull]
    public GraphConnectionInfo? Connection { get; set; }

    /// <summary>
    /// <para type="description">Request timeout in seconds.</para>
    /// </summary>
    [Parameter]
    public int TimeoutSeconds { get; set; } = 100;

    /// <summary>
    /// <para type="description">Number of times to repeat the request after throttling, a server error (5xx) or a lost connection.</para>
    /// </summary>
    [Parameter]
    public int RetryCount { get; set; } = 0;

    /// <summary>
    /// <para type="description">Delay between retries in milliseconds. A longer wait that the server asks for is kept, up to five minutes. When it asks for more, the command reports the error instead.</para>
    /// </summary>
    [Parameter]
    public int RetryDelayMilliseconds { get; set; } = 0;

    /// <summary>
    /// Reads the automatic replies.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    protected override async Task ProcessRecordAsync() {
        GraphCredential credential = DefaultSessions.RequireGraph(this, Connection).Credential;
        MicrosoftGraphUtils.TimeoutSeconds = TimeoutSeconds;
        GraphAutomaticReplies? replies = null;
        if (!await this.TryRequestAsync(credential, GraphRepeat.Safe, RetryCount, RetryDelayMilliseconds, async signedIn => replies = await MicrosoftGraphUtils.GetAutomaticRepliesAsync(signedIn, UserPrincipalName!, CancelToken), UserPrincipalName)) return;
        WriteObject(replies);
    }
}
