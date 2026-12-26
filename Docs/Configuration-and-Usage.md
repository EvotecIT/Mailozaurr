# Mailozaurr Configuration and Usage

This document collects the practical configuration model for Mailozaurr across its reusable application layer, the `mailozaurr` executable, and MCP usage.

It is meant to answer:

- how Mailozaurr models accounts and providers
- what settings and secrets belong to a profile
- which providers support which kinds of operations
- how to configure CLI storage and run common flows
- where PowerShell still fits today

## Core idea: profiles

Mailozaurr uses reusable `MailProfile` definitions for mailbox and send configuration.

A profile contains:

- `Id`: stable identifier such as `work-imap` or `alerts-smtp`
- `DisplayName`: human-friendly name
- `Kind`: provider/technology such as `imap`, `graph`, `gmail`, or `smtp`
- `DefaultSender`: default sender for send-capable profiles
- `DefaultMailbox`: default mailbox or principal for read-capable profiles
- `Settings`: non-secret provider settings
- secrets stored separately from the profile document

The shared model is implemented in:

- [MailProfile.cs](../Sources/Mailozaurr/MailProfile.cs)
- [MailProfileKind.cs](../Sources/Mailozaurr/MailProfileKind.cs)
- [MailProfileSettingsKeys.cs](../Sources/Mailozaurr/MailProfileSettingsKeys.cs)
- [MailSecretNames.cs](../Sources/Mailozaurr/MailSecretNames.cs)

## Typed delivery policies for applications

Each application owns its delivery configuration. Applications can construct the same Mailozaurr types
in code, bind them inside their own settings, or load JSON with
`MailDeliveryConfiguration.ParseJson` or `LoadJson`. An application chooses where it stores configuration.

A profile uses the existing `MailProfile` model. Graph, SMTP, Gmail, JMAP, SendGrid, Mailgun, and Amazon SES
share the same engine. A route selects profiles and sets retry and load-balancing policy.

```csharp
var configuration = new MailDeliveryConfiguration {
    Profiles = {
        ["primary"] = new() {
            Profile = new MailProfile {
                Kind = MailProfileKind.Smtp,
                DefaultSender = "reports@example.test",
                Settings = new() {
                    [MailProfileSettingsKeys.Server] = "relay-a.example.test",
                    [MailProfileSettingsKeys.AuthenticationEnabled] = "false",
                    [MailProfileSettingsKeys.SecureSocketOptions] = "StartTls"
                }
            }
        },
        ["backup"] = new() {
            Profile = new MailProfile {
                Kind = MailProfileKind.Smtp,
                DefaultSender = "reports@example.test",
                Settings = new() {
                    [MailProfileSettingsKeys.Server] = "relay-b.example.test",
                    [MailProfileSettingsKeys.AuthenticationEnabled] = "false",
                    [MailProfileSettingsKeys.SecureSocketOptions] = "StartTls"
                }
            }
        }
    },
    Routes = {
        ["reports"] = new() {
            Profiles = new() { "primary", "backup" },
            RetryCount = 10,
            Strategy = MailDeliveryStrategy.Failover
        }
    }
};
using var engine = new MailDeliveryEngine(configuration);
MailDeliveryResult result = await engine.SendAsync("reports", new DraftMessage {
    To = new() { new() { Address = "operations@example.test" } },
    Subject = "Weekly report",
    HtmlBody = html,
    TextBody = plainText
}, cancellationToken);
```

Use `RoundRobin` or `Random` to distribute starting profiles across messages. Known rejections still
advance through the remaining profiles. `RetryCount` adds passes over transient failures, with
`RetryDelay`, `RetryBackoff`, and `MaxRetryDelay` controlling their delay. Accepted messages and
uncertain submissions stop delivery. An explicit later `SendAsync` call is a new send.

An SMTP profile can instead configure `MailProfile.SmtpDelivery` with multiple `Servers`,
`Strategy`, `MaxAttempts`, and `CircuitBreakMinutes`. The canonical SMTP session handles those
host attempts. Route retry counts apply to provider invocations, while `SmtpDelivery.MaxAttempts`
bounds host attempts within one SMTP invocation. Keep an engine for the service or batch lifetime
to preserve round-robin position, reusable connections, and host cooldowns. Dispose it when done.

The same types can appear in each application's JSON.

```json
{
  "profiles": {
    "graph": {
      "profile": {
        "kind": "Graph",
        "defaultSender": "reports@example.test",
        "settings": {
          "tenantId": "00000000-0000-4000-8000-000000000001",
          "clientId": "00000000-0000-4000-8000-000000000002"
        }
      },
      "credentials": {
        "clientSecret": { "source": "file", "key": "/run/secrets/graph-mail-secret" }
      }
    },
    "smtp": {
      "profile": {
        "kind": "Smtp",
        "defaultSender": "reports@example.test",
        "settings": {
          "server": "smtp.example.test",
          "port": "587",
          "secureSocketOptions": "StartTls",
          "userName": "reports@example.test"
        }
      },
      "credentials": {
        "password": { "source": "environment", "key": "REPORTS_SMTP_PASSWORD" }
      }
    }
  },
  "routes": {
    "reports": { "profiles": ["graph", "smtp"], "retryCount": 2, "strategy": "Failover" }
  }
}
```

Credential keys use `MailSecretNames`. For example, SendGrid and Mailgun use `apiKey`, SES uses
`accessKeyId` and `secretAccessKey`, and Gmail can use an access token or refresh credentials.
Provider-specific settings use the existing `MailProfileSettingsKeys` contract.

Credentials resolve before every attempt. Atomically replace a mounted secret file to rotate it while
the application runs, or supply `IMailCredentialResolver` for the application's secret manager.
Environment references read the current process environment. Engine construction snapshots profile and
route settings. Recreate the engine when those settings change.

Fallback requires positive evidence that the provider did not accept the message. Transport loss during
submission stops the route. Cancellation during submission can also leave acceptance uncertain.
`MailDeliveryResult.Attempts` records the selected providers and whether each failure is retryable.
The engine does not persist messages. Applications that need durable delayed delivery can use Mailozaurr's
existing queue APIs and must preserve the acceptance decision before submitting again.

Treat delivery configuration as trusted application configuration because it selects credentials and
transport destinations. Typed sender, To/Cc/Bcc, ReplyTo, attachments, and message content use the common
`DraftMessage` contract. Raw routing headers are rejected. Graph uses direct MIME `sendMail` with
`Mail.Send`, and an explicit request-size rejection can fall back to another profile.

## Supported profile kinds

Current shared profile kinds are:

- `imap`
- `pop3`
- `graph`
- `gmail`
- `jmap`
- `smtp`
- `sendgrid`
- `mailgun`
- `ses`

## Capability model

Mailozaurr does not pretend every provider supports the same operations.

Default capabilities are defined in [MailCapabilityCatalog.cs](../Sources/Mailozaurr/MailCapabilityCatalog.cs).

In practice:

| Kind | Read/Search | Folders | Move/Mark/Delete | Send | Notes |
|---|---|---|---|---|---|
| `imap` | Yes | Yes | Yes | No | strong mailbox model |
| `pop3` | Yes | Virtual `INBOX` only | No normalized actions | No | UIDL-backed ids with content-hash fallback |
| `graph` | Yes | Yes | Yes | Yes | also supports rules/events/permissions |
| `gmail` | Yes | Yes | Yes | Yes | Gmail-specific threads/labels |
| `jmap` | Yes | Yes | No normalized actions | When the server advertises submission | native mailboxes, email queries, changes, threads, and identities |
| `smtp` | No | No | No | Yes | send only |
| `sendgrid` | No | No | No | Yes | send only |
| `mailgun` | No | No | No | Yes | send only |
| `ses` | No | No | No | Yes | send only |

## Common settings and secrets

Common non-secret setting keys include:

- `server`
- `port`
- `userName`
- `folder`
- `mailbox`
- `clientId`
- `tenantId`
- `certificatePath`
- `redirectUri`
- `authFlow`
- `loginHint`
- `tokenExpiresOn`
- `authMode`
- `secureSocketOptions`
- `useSsl`

Common secret names include:

- `password`
- `clientSecret`
- `accessToken`
- `refreshToken`
- `certificatePassword`

## Minimum provider guidance

The shared validator lives in [MailProfileValidator.cs](../Sources/Mailozaurr/MailProfileValidator.cs).

The practical minimum shape by provider is:

### IMAP / POP3 / SMTP

Usually define:

- `kind`
- `server`
- optional `port`
- optional `userName`
- `password` secret when using username/password auth
- for Microsoft 365 without a user, `authFlow=appOnly` with `clientId`, `tenantId` and a `clientSecret` secret or `certificatePath`

Recommended:

- `defaultMailbox` for read profiles
- `defaultSender` for send profiles

### Graph

Usually define:

- `kind=graph`
- mailbox through `defaultMailbox` or `mailbox`

Then choose one auth story:

- interactive login and saved tokens
- access token
- `clientId` + `tenantId` + `clientSecret`
- `clientId` + `tenantId` + `certificatePath`
- `authFlow=managedIdentity` on an Azure resource, with no secret

Add `cloud=USGov`, `cloud=USGovDoD` or `cloud=China` for a tenant in one of those clouds. Without it, the profile uses the
worldwide cloud. SMTP, IMAP and POP3 profiles with `authFlow=appOnly` take the same setting and need the
[mail server of that cloud](OAuthFlows.md#us-government-and-china-clouds).

### Gmail

Usually define:

- `kind=gmail`
- mailbox through `defaultMailbox` or `mailbox`

Then choose one auth story:

- interactive login and saved tokens
- access token
- `clientId` + `clientSecret` + `refreshToken`

### JMAP

Define:

- `kind=jmap`
- `jmapSessionUrl` as the provider's absolute HTTPS Session resource
- an `accessToken` secret

Optional settings include `jmapAccountId`, and `jmapIdentityId` to always send with one identity. Cross-origin API and upload URLs are rejected unless the profile explicitly sets `jmapAllowCrossOriginApiUrl=true`; use that override only for a provider whose deployment you trust.

### SendGrid / Mailgun / SES

These are send-only profiles. The exact provider-specific settings are still best treated as provider-specific recipes, but they fit the same profile model and shared send surface.

## Storage locations

By default, the application layer stores reusable state under a `Mailozaurr` directory inside local application data.

The path resolver is implemented in [MailApplicationPaths.cs](../Sources/Mailozaurr/MailApplicationPaths.cs).

Default subdirectories are:

- `Profiles`
- `Secrets`
- `Drafts`
- `ActionPlanBatches`

Environment variable overrides:

- `MAILOZAURR_PROFILE_DIRECTORY`
- `MAILOZAURR_SECRET_DIRECTORY`
- `MAILOZAURR_DRAFT_DIRECTORY`
- `MAILOZAURR_ACTION_PLAN_DIRECTORY`

The CLI also supports per-run overrides:

- `--profiles-dir`
- `--secrets-dir`
- `--drafts-dir`
- `--plan-batches-dir`

## PowerShell profile and JMAP usage

PowerShell 5.1 and PowerShell 7 use the same profile and protected-secret stores as the application layer. Create and diagnose a JMAP profile without putting the bearer token in command history:

```powershell
$settings = @{
    jmapSessionUrl = 'https://mail.example.com/.well-known/jmap'
}
New-MailProfile -ProfileId work-jmap -DisplayName 'Work JMAP' -Kind Jmap -Settings $settings

$token = Read-Host 'JMAP access token' -AsSecureString
Set-MailProfileSecret -ProfileId work-jmap -Name accessToken -Value $token

Test-MailProfile -ProfileId work-jmap
Get-JMAPSession -ProfileId work-jmap
Get-JMAPMailbox -ProfileId work-jmap
Search-JMAPEmail -ProfileId work-jmap -Subject Invoice -Limit 25
```

### Sending through JMAP

`Send-JMAPEmail`, `mailozaurr send --profile work-jmap` and `application.Send` all use the same JMAP submission:

```powershell
Test-MailProfile -ProfileId work-jmap -Connection -Scope Send
Get-JMAPIdentity -ProfileId work-jmap
Send-JMAPEmail -ProfileId work-jmap -To 'ops@example.com' -Subject 'Report' -Text 'Attached.' -Attachment .\report.pdf
```

- Submission is a property of the server and account, so it isn't listed as a fixed capability of JMAP profiles. The `Send` test checks that the session advertises it and that the account has an identity. It doesn't create a message.
- The identity comes from `-IdentityId`, then the profile's `jmapIdentityId`, then the identity whose address or `*@domain` matches the sender. Without a match nothing is sent. The identity's own Bcc and Reply-To addresses are applied.
- The message is created in Drafts and moved to Sent when the server accepts it. A rejected message is removed again.
- An accepted message can still have failed for some recipients. They are in `RejectedRecipients`, and the rest are in `AcceptedRecipients`. A delivery route lists them in the attempt's `RejectedRecipients`.
- `delivery_unconfirmed` (`DeliveryUnknown`) means the submission was sent but its result was lost. The message may have been delivered. Confirm the delivery before sending again. `ProviderMessageId` names the created message; in PowerShell it's on the error's `TargetObject`. A copy that is missing from Sent, or still marked as a draft, doesn't prove that the message wasn't sent.
- Scheduled sending and queueing after a failure aren't available for JMAP.

Profile mutation commands support `-WhatIf`; destructive removal commands also use PowerShell confirmation semantics. `-ProfileDirectory` and `-SecretDirectory` are available on these cmdlets for isolated automation or test stores. Secret references may reuse a same-name secret within the same profile. Cross-profile references are rejected, including when the legacy `-AllowCrossProfileReference` compatibility switch is supplied, because Mailozaurr cannot safely infer provider, tenant, client, origin, and purpose compatibility from a secret name.

## Resumable mailbox synchronization

`Get-MailChange`, `mailozaurr mail changes`, the `mail_changes_get` MCP tool and `application.ChangeFeeds` return one page of changes and a cursor for the next one:

```csharp
var application = new MailApplicationBuilder().Build();
string? cursor = LoadCursor();
MailChangeFeedResult page;
do {
    page = await application.ChangeFeeds.GetChangesAsync(new MailChangeFeedRequest {
        ProfileId = "work-imap",
        FolderId = "INBOX",
        Cursor = cursor
    }, cancellationToken);
    if (page.ResetRequired) {
        ForgetFolder();
        cursor = null;
        continue;
    }
    foreach (MailChangeItem change in page.Changes) {
        if (change.Kind == MailChangeKind.Delete) Remove(change.MessageId);
        else AddOrUpdate(change.MessageId, change.Subject, change.Flags);
    }
    cursor = page.NextCursor;
    SaveCursor(cursor);
} while (page.HasMore || page.ResetRequired);
```

Save the cursor after the page has been processed. A message can be returned again when it changes while pages are being read, so handle changes as add-or-update.

IMAP and Graph list the folder when there is no cursor. Gmail needs a history identifier to start from. For IMAP, `CursorKind` tells how changes are found:

| `CursorKind` | Server support | How it works |
|---|---|---|
| `durable-qresync` | QRESYNC | The server reports changed and removed messages. The cursor stays small. |
| `durable-condstore` | CONDSTORE | The server reports flag changes. Removed messages are found by comparing UIDs. |
| `durable-uid` | neither | Each read lists the UIDs and flags in the folder and compares them with the cursor. |

The last two kinds keep the known UIDs in the cursor, so it grows with gaps in the folder's UIDs. A cursor works only with the account and folder that created it. Using it elsewhere is an error. With a custom IMAP session factory the account isn't known, so the cursor is tied to the profile ID instead. When you point that profile at another account, discard both the cursor and what you stored for its folders.

`ResetRequired` means that changes since the cursor can't be determined any more. Discard what you stored for the folder and start without a cursor. Gmail can't list a mailbox this way, so synchronize it in full and start from a new history identifier. `ResetReason` is one of:

- `uidvalidity-changed`: the IMAP server renumbered the folder, for example after a restore or a mailbox move.
- `modseq-regressed`: the IMAP server's change counter went backwards.
- `capability-lost`: the IMAP server no longer offers the extension the cursor depends on.
- `cursor-expired`: Graph or Gmail no longer keeps history back to the cursor.

## Testing mail code

`InMemoryMailInbox` replaces the providers in tests. It captures what would have been sent and doesn't open connections or read credentials. There are three ways to plug it in:

```csharp
var inbox = new InMemoryMailInbox();

// The same configuration, routes and retry policy as production.
using var engine = inbox.CreateDeliveryEngine(configuration);

// Every send made through the application services, the CLI layer or MCP tools.
var application = new MailApplicationBuilder().UseInMemoryInbox(inbox).Build();

// One provider for code that takes IMailSendHandler.
IMailSendHandler handler = inbox.CreateSendHandler(MailProfileKind.Smtp);
```

`inbox.Messages` has the delivered messages and `inbox.Submissions` has every attempt. Each one has the envelope (including Bcc recipients), the MIME message, bodies and attachments.

Queue responses to test failures. Each is used once, in order, and messages are accepted when the queue is empty:

| Response | What the application sees |
|---|---|
| `Reject()` | Permanent rejection. Delivery moves to the next profile. |
| `RejectRecipients("bad@example.test")` | The message is refused because of those recipients. |
| `AcceptExcept("bad@example.test")` | The message is accepted for everyone else. |
| `Throttle()` | Temporary rejection. The retry policy applies. |
| `TimeOut()` | The connection timed out before submission. The retry policy applies. |
| `LoseConfirmation()` | The message may have been accepted. Delivery stops, so it isn't sent twice. |

`inbox.RejectRecipient("bad@example.test")` refuses an address on every message until `Clear()`. An application built with an inbox refuses to process the pending-message queue, because queued messages would go to their real providers.

## CLI usage overview

The executable is built from [Mailozaurr.Cli](../Sources/Mailozaurr.Cli). It is a thin command and MCP surface over reusable workflows in the public `Mailozaurr` assembly. Until the CLI package is publicly released, run it from this checkout or from a locally built PowerForge artifact.

To inspect current commands:

```powershell
dotnet run --project Sources/Mailozaurr.Cli -- --help
```

Main command groups:

- `profile ...`
- `draft ...`
- `send ...`
- `queue ...`
- `mail ...`
- `mcp serve`

Most commands support `--json`, which is the preferred mode for automation.

### Orphaned profile secrets

Inspect the secret store after profiles have been moved, restored, or edited outside the application:

```powershell
mailozaurr profile inspect-orphan-secrets --json
```

The report contains structured secret sets whose profile no longer exists. It also lists ambiguous legacy keys separately without exposing their protected values. Cleanup removes only the structured orphan sets; ambiguous legacy keys are retained because Mailozaurr cannot prove where the profile identifier ends and the secret name begins.

The built-in file stores coordinate cleanup with profile writes so a profile created in another process cannot lose its secrets. Applications that replace the stores should implement `IMailProfileMaintenanceCoordinator` together with `IMailProfileSecretMaintenanceStore`, or inject an `IMailProfileSecretMaintenanceService` that provides equivalent coordination.

```powershell
mailozaurr profile cleanup-orphan-secrets --json
```

## Common CLI recipes

### Generic IMAP profile

```powershell
mailozaurr profile create --profile work-imap --kind imap --name "Work IMAP" `
  --default-mailbox user@example.com `
  --setting server=imap.example.com `
  --setting port=993 `
  --setting userName=user@example.com `
  --json

$env:MAILOZAURR_IMAP_PASSWORD = '<password>'
mailozaurr profile set-secret --profile work-imap --name password `
  --value-env MAILOZAURR_IMAP_PASSWORD --json
Remove-Item Env:MAILOZAURR_IMAP_PASSWORD

mailozaurr profile test --profile work-imap --scope mailbox --json
```

### Generic POP3 profile

```powershell
mailozaurr profile create --profile archive-pop3 --kind pop3 --name "Archive POP3" `
  --default-mailbox user@example.com `
  --setting server=pop.example.com `
  --setting port=995 `
  --setting userName=user@example.com `
  --json

$env:MAILOZAURR_POP3_PASSWORD = '<password>'
mailozaurr profile set-secret --profile archive-pop3 --name password `
  --value-env MAILOZAURR_POP3_PASSWORD --json
Remove-Item Env:MAILOZAURR_POP3_PASSWORD

mailozaurr profile test --profile archive-pop3 --scope mailbox --json
mailozaurr mail folders --profile archive-pop3 --json
mailozaurr mail search --profile archive-pop3 --query Invoice --json
```

Normalized POP3 operations expose one virtual `INBOX`. Message ids prefer the server UIDL as `uid:<value>` and fall back to `hash:<sha256>:<occurrence>` when UIDL is unavailable. The fallback verifies message content and disambiguates byte-identical entries by their newest-first occurrence while those entries coexist; only UIDL provides a server-owned persistent identity across mailbox mutations. Use the returned id unchanged with `mail get` and attachment commands.

### Generic SMTP profile

```powershell
mailozaurr profile create --profile alerts-smtp --kind smtp --name "Alerts SMTP" `
  --default-sender alerts@example.com `
  --setting server=smtp.example.com `
  --setting port=587 `
  --setting userName=alerts@example.com `
  --setting useSsl=true `
  --json

$env:MAILOZAURR_SMTP_PASSWORD = '<password>'
mailozaurr profile set-secret --profile alerts-smtp --name password `
  --value-env MAILOZAURR_SMTP_PASSWORD --json
Remove-Item Env:MAILOZAURR_SMTP_PASSWORD

mailozaurr profile test --profile alerts-smtp --scope send --json
```

`profile test --json` keeps the existing summary fields and also returns ordered `Stages`. Each stage identifies the observable profile, session, mailbox, provider-probe, or send-preflight phase, its duration, target, failure code, and typed `Evidence` when the provider exposes it.

The evidence is deliberately provider-neutral and non-secret:

- IMAP, POP3, and SMTP report observed connection, authentication, TLS, advertised capability, and authentication-mechanism facts. Mailbox probes add bounded count/cursor evidence where available.
- Graph calls the users endpoint to verify the selected identity. It never treats a configured mailbox string as authentication proof. JWT `scp` and `roles` values are shown only as non-authoritative, token-declared evidence after that live request succeeds; opaque tokens are reported as unavailable rather than guessed.
- Gmail calls `users.getProfile` and reports the verified email address, message/thread totals, and history cursor. OAuth permissions remain unavailable unless the provider supplies authoritative scope metadata.
- Send preflight is non-destructive. It reports the validation depth and whether readiness is known; it does not claim that a message, envelope, or recipient was accepted.

Mailozaurr reports the combined session operation exposed by each provider factory; it does not invent separate DNS, TCP, TLS, or authentication timings when those boundaries are not observable.

### Microsoft Graph profile

```powershell
$env:MAILOZAURR_GRAPH_CLIENT_SECRET = '<client-secret>'
mailozaurr profile graph-bootstrap --profile work-graph --name "Work Graph" `
  --mailbox user@example.com `
  --client-id <app-id> `
  --tenant-id <tenant-id> `
  --client-secret-env MAILOZAURR_GRAPH_CLIENT_SECRET `
  --json
Remove-Item Env:MAILOZAURR_GRAPH_CLIENT_SECRET

mailozaurr profile auth-status --profile work-graph --json
mailozaurr profile test --profile work-graph --scope mailbox --json
```

### Microsoft 365 profiles without a user

On an Azure resource with a managed identity, a Graph profile needs no secret. Add `--client-id` for a user-assigned identity.

```powershell
mailozaurr profile graph-bootstrap --profile azure-alerts --name "Azure alerts" `
  --mailbox alerts@contoso.com `
  --managed-identity `
  --json
```

SMTP, IMAP and POP3 profiles can sign in as an app registration:

```powershell
mailozaurr profile create --profile alerts-smtp --kind smtp --name "Alerts" `
  --default-sender alerts@contoso.com `
  --setting server=smtp.office365.com `
  --setting port=587 `
  --setting secureSocketOptions=StartTls `
  --setting userName=alerts@contoso.com `
  --setting authFlow=appOnly `
  --setting clientId=<app-id> `
  --setting tenantId=<tenant-id> `
  --json

$env:MAILOZAURR_APP_CLIENT_SECRET = '<client-secret>'
mailozaurr profile set-secret --profile alerts-smtp --name clientSecret `
  --value-env MAILOZAURR_APP_CLIENT_SECRET --json
Remove-Item Env:MAILOZAURR_APP_CLIENT_SECRET
```

Use `certificatePath` and a `certificatePassword` secret instead of `clientSecret` to sign in with a certificate.
[OAuthFlows.md](./OAuthFlows.md#microsoft-365-without-a-user-password) lists what an administrator has to set up in Microsoft Entra and Exchange Online.

### Gmail profile

```powershell
$env:MAILOZAURR_GMAIL_CLIENT_SECRET = '<client-secret>'
$env:MAILOZAURR_GMAIL_REFRESH_TOKEN = '<refresh-token>'
mailozaurr profile gmail-bootstrap --profile personal-gmail --name "Personal Gmail" `
  --mailbox user@gmail.com `
  --client-id <client-id> `
  --client-secret-env MAILOZAURR_GMAIL_CLIENT_SECRET `
  --refresh-token-env MAILOZAURR_GMAIL_REFRESH_TOKEN `
  --json
Remove-Item Env:MAILOZAURR_GMAIL_CLIENT_SECRET
Remove-Item Env:MAILOZAURR_GMAIL_REFRESH_TOKEN

mailozaurr profile auth-status --profile personal-gmail --json
mailozaurr profile test --profile personal-gmail --scope mailbox --json
```

### Search and retrieve mail

```powershell
mailozaurr mail folders --profile work-imap --compact --json
mailozaurr mail search --profile work-imap --folder Inbox --query Invoice --compact --json
mailozaurr mail get --profile work-imap --folder Inbox --message-id 123 --compact --json
mailozaurr mail attachments --profile work-imap --folder Inbox --message-id 123 --json
mailozaurr mail save-attachments --profile work-imap --folder Inbox --message-id 123 --path C:\Temp\Attachments --json
```

When `--path` names a directory, saved files keep a readable prefix and add a deterministic SHA-256 identity suffix from the exact provider filename plus the profile, mailbox, folder, message, and provider/per-part identity. This prevents distinct remote names, repeated same-name parts, and cross-message batch saves from overwriting one another after path removal, character replacement, or case folding. An explicit file path is used unchanged.

### Save drafts and queue sends

```powershell
mailozaurr draft save --draft weekly-update --name "Weekly update" --profile alerts-smtp `
  --to team@example.com --subject "Weekly update" --text "Status attached." --json

mailozaurr send --draft weekly-update --json
mailozaurr send --profile alerts-smtp --message-file ./invoice.eml --to accounting@example.com --json
mailozaurr queue list --compact --json
mailozaurr queue process --json
```

Send commands attempt immediate delivery by default. Use `--queue-on-failure` to persist a message only when that immediate attempt fails.

### Preview before destructive actions

```powershell
mailozaurr mail preview-delete --profile work-imap --folder Inbox --message-id 123 --json
mailozaurr mail delete --profile work-imap --folder Inbox --message-id 123 --confirm-token <token> --json
```

## MCP usage overview

The MCP server is hosted by the same executable:

```powershell
mailozaurr mcp serve
```

The MCP tool surface is implemented in [MailMcpTools.cs](../Sources/Mailozaurr.Cli/Mcp/MailMcpTools.cs).

Current tool areas include:

- profile listing, save, delete, bootstrap, login, auth status, and live tests
- folder listing and folder-alias discovery
- search, get, batch get, and attachment save
- drafts, send, and queue operations
- preview and execution for read/flag/move/archive/trash/delete actions
- action-plan import/export, execution, and stored batch management

A minimal MCP client entry looks like:

```json
{
  "command": "mailozaurr",
  "args": ["mcp", "serve"]
}
```

## PowerShell usage today

PowerShell remains a first-class surface, but it does not use the same profile-oriented headless workflow yet in the same way as the CLI and MCP layers.

Today the best PowerShell references are:

- [README.MD](../README.MD) for module usage and examples
- [OAuthFlows.md](./OAuthFlows.md) for OAuth flows
- [PGP.md](./PGP.md) for PGP support
- the scripts under [Examples](../Examples)

## Recipes and provider-specific guidance

Because Mailozaurr supports many providers and auth stories, examples matter.

When adding a new provider recipe:

- document the minimum profile shape
- show both settings and secrets
- include a live verification command such as `profile test`
- keep reusable logic in shared layers and keep wrapper-specific steps in wrapper docs

If a feature is reusable across CLI, MCP, GUI, or PowerShell, it should follow the placement rules in [Platform-Architecture.md](./Platform-Architecture.md).
