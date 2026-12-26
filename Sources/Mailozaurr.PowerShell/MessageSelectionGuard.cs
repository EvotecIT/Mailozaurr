using System.Collections;

namespace Mailozaurr.PowerShell;

/// <summary>Stops a deletion when a parameter that should narrow it down has no effect.</summary>
internal static class MessageSelectionGuard {
    /// <summary>Checks the parameters that choose messages, before the first request.</summary>
    /// <param name="command">Command that reads the messages and can delete them.</param>
    /// <param name="all">Whether -All was given.</param>
    /// <param name="delete">Whether -Delete was given.</param>
    /// <param name="ignoredWithAll">Parameters that have no effect together with -All.</param>
    /// <param name="otherFilters">Parameters that also have an effect with -All.</param>
    /// <param name="unused">Parameters the command never uses.</param>
    /// <param name="alternative">What to use instead of those.</param>
    /// <exception cref="PipelineStoppedException">A deletion would remove more messages than the parameters describe.</exception>
    internal static void Check(PSCmdlet command, bool all, bool delete, string[] ignoredWithAll, string[] otherFilters, string[] unused, string alternative = "") {
        List<string> given = Given(command, unused);
        if (given.Count > 0) {
            string names = Join(given);
            if (delete) Stop(command, $"{command.MyInvocation.MyCommand.Name} doesn't use {names}, so -Delete would delete other messages too. {alternative}");
            command.WriteWarning($"{command.MyInvocation.MyCommand.Name} - {names} is ignored.");
        }

        List<string> empty = Given(command, ignoredWithAll.Concat(otherFilters)).Where(name => IsEmpty(command.MyInvocation.BoundParameters[name])).ToList();
        if (delete && empty.Count > 0) {
            Stop(command, $"{Join(empty)} has no value and would be ignored, so -Delete would delete other messages too. Give it a value or leave it out.");
        }

        given = Given(command, ignoredWithAll).Except(empty).ToList();
        if (all && given.Count > 0) {
            string names = Join(given);
            if (delete) Stop(command, $"-All ignores {names}, so -Delete would delete other messages too. Leave out -All to delete only the messages that match, or leave out {names} to delete all messages.");
            command.WriteWarning($"{command.MyInvocation.MyCommand.Name} - {names} is ignored because of -All.");
        }
    }

    private static List<string> Given(PSCmdlet command, IEnumerable<string> names) => names.Where(command.MyInvocation.BoundParameters.ContainsKey).ToList();

    private static bool IsEmpty(object? value) => value switch {
        null => true,
        string text => string.IsNullOrWhiteSpace(text),
        ICollection items => items.Count == 0 || items.Cast<object?>().Any(item => item == null),
        _ => false
    };

    private static string Join(IEnumerable<string> names) => string.Join(", ", names.Select(name => "-" + name));

    internal static void Stop(PSCmdlet command, string message) =>
        command.ThrowTerminatingError(new ErrorRecord(new PSArgumentException(message), "DeletesMoreThanSelected", ErrorCategory.InvalidArgument, null));
}
