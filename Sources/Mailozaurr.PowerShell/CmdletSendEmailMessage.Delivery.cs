using Mailozaurr;
using System;
using System.Linq;
using System.Management.Automation;

namespace Mailozaurr.PowerShell;

public sealed partial class CmdletSendEmailMessage {
    /// <summary>
    /// <para>Domain that signs the message with DKIM (the d= tag). SMTP only. Requires <c>-DkimSelector</c> and a private key.</para>
    /// </summary>
    [Parameter]
    public string? DkimDomain { get; set; }

    /// <summary>
    /// <para>Selector under which the DKIM public key is published (the s= tag).</para>
    /// </summary>
    [Parameter]
    public string? DkimSelector { get; set; }

    /// <summary>
    /// <para>Path to the unencrypted PEM private key used for DKIM signing (RSA or Ed25519).</para>
    /// </summary>
    [Parameter]
    public string? DkimPrivateKeyPath { get; set; }

    /// <summary>
    /// <para>PEM text of the DKIM private key, for keys kept in a secret store. Use instead of <c>-DkimPrivateKeyPath</c>.</para>
    /// </summary>
    [Parameter]
    public string? DkimPrivateKey { get; set; }

    /// <summary>
    /// <para>Headers to DKIM sign instead of the default set. From and the unsubscribe headers are always signed.</para>
    /// </summary>
    [Parameter]
    public string[]? DkimHeader { get; set; }

    /// <summary>
    /// <para>Unsubscribe targets for the List-Unsubscribe header: a mailto address, an https URL, or one of each. With Microsoft Graph only for a complete message.</para>
    /// </summary>
    [Parameter]
    public string[]? ListUnsubscribe { get; set; }

    /// <summary>
    /// <para>Adds List-Unsubscribe-Post for RFC 8058 one-click unsubscribe. The https URL given to <c>-ListUnsubscribe</c> must accept the POST.</para>
    /// </summary>
    [Parameter]
    public SwitchParameter ListUnsubscribeOneClick { get; set; }

    /// <summary>
    /// <para>Proxy for the SMTP connection, such as socks5://proxy.example.com:1080. Schemes: socks4, socks4a, socks5, http and https. SMTP only.</para>
    /// </summary>
    [Parameter]
    public string? Proxy { get; set; }

    /// <summary>
    /// <para>Credentials for the proxy.</para>
    /// </summary>
    [Parameter]
    [Credential]
    public PSCredential? ProxyCredential { get; set; }

    private DkimSigningOptions? _dkim;
    private ListUnsubscribeOptions? _unsubscribe;
    private MailProxyOptions? _proxy;

    /// <summary>Validates the delivery options before anything is composed or connected.</summary>
    private void ResolveDeliveryOptions() {
        _dkim = null;
        _unsubscribe = null;
        _proxy = null;
        bool graph = Graph || MgGraphRequest;
        bool smtp = !graph && !SendGrid && EmailProvider == EmailProvider.None;

        bool dkimRequested = new[] { nameof(DkimDomain), nameof(DkimSelector), nameof(DkimPrivateKeyPath), nameof(DkimPrivateKey), nameof(DkimHeader) }
            .Any(MyInvocation.BoundParameters.ContainsKey);
        if (!smtp && (dkimRequested || !string.IsNullOrWhiteSpace(Proxy) || ProxyCredential != null)) {
            throw new PSArgumentException("DKIM and proxy parameters apply to SMTP only. API providers sign and connect on their own terms.");
        }

        if (dkimRequested) {
            bool hasPath = !string.IsNullOrWhiteSpace(DkimPrivateKeyPath);
            if (string.IsNullOrWhiteSpace(DkimDomain) || string.IsNullOrWhiteSpace(DkimSelector) ||
                hasPath == !string.IsNullOrWhiteSpace(DkimPrivateKey)) {
                throw new PSArgumentException("DKIM signing needs -DkimDomain, -DkimSelector and either -DkimPrivateKeyPath or -DkimPrivateKey.");
            }

            _dkim = hasPath
                ? DkimSigningOptions.FromFile(DkimDomain!, DkimSelector!, PowerShellFileSystemPath.Resolve(SessionState, DkimPrivateKeyPath!), DkimHeader)
                : new DkimSigningOptions(DkimDomain!, DkimSelector!, DkimPrivateKey!, DkimHeader);
        }

        if (ListUnsubscribe is { Length: > 0 }) {
            if (graph && _prepared == null) {
                throw new PSArgumentException("Microsoft Graph only accepts custom headers starting with 'x-', so List-Unsubscribe cannot be sent. Use SMTP or another provider.");
            }

            _unsubscribe = ListUnsubscribeOptions.FromTargets(ListUnsubscribe, ListUnsubscribeOneClick.IsPresent);
        } else if (ListUnsubscribeOneClick.IsPresent) {
            throw new PSArgumentException("-ListUnsubscribeOneClick requires -ListUnsubscribe with an https URL.");
        }

        _proxy = MailProxyCmdletSupport.Create(Proxy, ProxyCredential);
    }

    /// <summary>Custom headers for API providers, including the unsubscribe headers.</summary>
    private Dictionary<string, string>? CreateProviderHeaders() {
        if (Headers == null && _unsubscribe == null) {
            return null;
        }

        var headers = Headers?.Cast<DictionaryEntry>().ToDictionary(d => d.Key?.ToString() ?? string.Empty, d => d.Value?.ToString() ?? string.Empty)
            ?? new Dictionary<string, string>();
        _unsubscribe?.AddTo(headers);
        return headers;
    }
}
