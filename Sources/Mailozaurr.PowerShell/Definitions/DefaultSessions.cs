using System.Management.Automation.Runspaces;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Mailozaurr.PowerShell;

/// <summary>
/// The connections that commands use when none is given. Each runspace has its own.
/// </summary>
/// <remarks>
/// Connect-EmailGraph, Connect-IMAP and Connect-POP3 set the connection, and a connection attempt that fails leaves none.
/// The matching Disconnect command removes the connection it closes.
/// </remarks>
public static class DefaultSessions {
    private static readonly ConditionalWeakTable<Runspace, Sessions> _byRunspace = new();
    // A command continues on other threads after its first await, where no runspace is known.
    private static readonly AsyncLocal<Sessions?> _command = new();

    /// <summary>Current Microsoft Graph connection.</summary>
    public static GraphConnectionInfo? GraphSession {
        get => Find()?.Graph;
        set => Get().Graph = value;
    }

    /// <summary>Current IMAP connection.</summary>
    public static ImapConnectionInfo? ImapSession {
        get => Find()?.Imap;
        set => Get().Imap = value;
    }

    /// <summary>Current POP3 connection.</summary>
    public static PopConnectionInfo? Pop3Session {
        get => Find()?.Pop3;
        set => Get().Pop3 = value;
    }

    /// <summary>Keeps the sessions of the current runspace available to the asynchronous work that starts before the result is disposed.</summary>
    internal static CommandScope EnterCommand() => new(Runspace.DefaultRunspace);

    private static Sessions? Find() => _command.Value ?? (Runspace.DefaultRunspace is { } runspace ? _byRunspace.GetOrCreateValue(runspace) : null);

    // Without a runspace, as in a .NET host, the value belongs to the asynchronous flow.
    private static Sessions Get() => Find() ?? (_command.Value = new Sessions());

    internal readonly struct CommandScope : IDisposable {
        private readonly Sessions? _previous;

        internal CommandScope(Runspace? runspace) {
            _previous = _command.Value;
            if (runspace != null) _command.Value = _byRunspace.GetOrCreateValue(runspace);
        }

        public void Dispose() => _command.Value = _previous;
    }

    private sealed class Sessions {
        internal volatile GraphConnectionInfo? Graph;
        internal volatile ImapConnectionInfo? Imap;
        internal volatile PopConnectionInfo? Pop3;
    }
}
