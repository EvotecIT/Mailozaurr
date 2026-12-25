using MailKit.Net.Imap;
using MailKit.Security;

namespace Mailozaurr.Tests;

public sealed class ImapChangeFeedTests {
    public static TheoryData<string, string> Servers => new() {
        { "", "durable-uid" },
        { "CONDSTORE", "durable-condstore" },
        { "ENABLE CONDSTORE QRESYNC", "durable-qresync" }
    };

    [Theory]
    [MemberData(nameof(Servers))]
    public async Task ResumesWithNewChangedAndExpungedMessages(string extensions, string cursorKind) {
        await using var server = new LoopbackImapFolder(extensions);
        for (var index = 1; index <= 4; index++) server.Add("message " + index);
        var first = await ReadAsync(server);
        Assert.Equal(cursorKind, first.CursorKind);
        Assert.Equal(new[] { "+1[]", "+2[]", "+3[]", "+4[]" }, Describe(first));

        server.SetFlags(2, "\\Seen \\Flagged");
        server.Expunge(3);
        server.Add("message 5", "\\Seen \\Recent");
        var second = await ReadAsync(server, first.NextCursor);
        var third = await ReadAsync(server, second.NextCursor);

        Assert.Equal(new[] { "+2[\\Seen \\Flagged]", "+5[\\Seen]", "-3" }, Describe(second));
        Assert.Equal("message 5", second.Changes[1].Subject);
        Assert.False(second.HasMore);
        Assert.Empty(third.Changes);
        Assert.False(third.ResetRequired);
    }

    [Theory]
    [MemberData(nameof(Servers))]
    public async Task ChangesMadeBetweenPagesReachTheCaller(string extensions, string cursorKind) {
        await using var server = new LoopbackImapFolder(extensions);
        for (var index = 1; index <= 5; index++) server.Add("message " + index);
        var page = await ReadAsync(server, max: 2);
        Assert.Equal(cursorKind, page.CursorKind);
        Assert.Equal(new[] { "+1[]", "+2[]" }, Describe(page));
        Assert.True(page.HasMore);

        // 1 was returned already and 4 wasn't.
        server.SetFlags(1, "\\Answered");
        server.Expunge(2);
        server.Expunge(4);
        var state = new Dictionary<string, string> { ["1"] = "", ["2"] = "" };
        // A caller stops as soon as HasMore is false, so everything has to be there by then.
        for (var reads = 0; page.HasMore && reads < 10; reads++) {
            page = await ReadAsync(server, page.NextCursor, max: 2);
            foreach (var change in page.Changes) {
                if (change.Kind == MailChangeKind.Delete) state.Remove(change.MessageId);
                else state[change.MessageId] = string.Join(" ", change.Flags!);
            }
        }

        Assert.False(page.HasMore);
        Assert.Equal(new[] { "1=\\Answered", "3=", "5=" }, state.OrderBy(entry => entry.Key).Select(entry => entry.Key + "=" + entry.Value));
    }

    [Theory]
    [MemberData(nameof(Servers))]
    public async Task ManyFlagChangesArePagedWithoutLosingAny(string extensions, string cursorKind) {
        await using var server = new LoopbackImapFolder(extensions);
        for (var index = 1; index <= 5; index++) server.Add("message " + index);
        var page = await ReadAsync(server);
        Assert.Equal(cursorKind, page.CursorKind);
        for (uint uid = 1; uid <= 5; uid++) server.SetFlags(uid, "\\Seen");

        var seen = new List<string>();
        do {
            page = await ReadAsync(server, page.NextCursor, max: 2);
            Assert.InRange(page.Changes.Count, 1, 2);
            seen.AddRange(page.Changes.Select(change => change.MessageId));
        } while (page.HasMore);

        Assert.Equal(new[] { "1", "2", "3", "4", "5" }, seen);
    }

    [Fact]
    public async Task MessageThatArrivesUnannouncedDuringAPagedReadIsNotSkipped() {
        await using var server = new LoopbackImapFolder("ENABLE CONDSTORE QRESYNC");
        for (var index = 1; index <= 3; index++) server.Add("message " + index);
        var page = await ReadAsync(server);
        server.SetFlags(3, "\\Seen");
        server.DuringChangeQuery = () => {
            server.Add("unannounced");
            server.SetFlags(1, "\\Seen");
            server.SetFlags(2, "\\Seen");
        };

        var seen = new HashSet<string>();
        do {
            page = await ReadAsync(server, page.NextCursor, max: 2);
            seen.UnionWith(page.Changes.Select(change => change.MessageId));
        } while (page.HasMore);

        Assert.Equal(new[] { "1", "2", "3", "4" }, seen.OrderBy(id => id));
    }

    [Theory]
    [MemberData(nameof(Servers))]
    public async Task UidValidityChangeRequiresReset(string extensions, string cursorKind) {
        await using var server = new LoopbackImapFolder(extensions);
        server.Add("before");
        var first = await ReadAsync(server);

        server.UidValidity++;
        var second = await ReadAsync(server, first.NextCursor);

        Assert.True(second.ResetRequired);
        Assert.Equal("uidvalidity-changed", second.ResetReason);
        Assert.Equal(cursorKind, second.CursorKind);
        Assert.Null(second.NextCursor);
        Assert.Empty(second.Changes);
    }

    [Fact]
    public async Task LostExtensionOrModSequenceHistoryRequiresReset() {
        await using var server = new LoopbackImapFolder("ENABLE CONDSTORE QRESYNC");
        server.Add("message");
        var first = await ReadAsync(server);

        server.Extensions = "CONDSTORE";
        Assert.Equal("capability-lost", (await ReadAsync(server, first.NextCursor)).ResetReason);
        server.Extensions = "ENABLE CONDSTORE QRESYNC";
        server.ResetModSeq();
        Assert.Equal("modseq-regressed", (await ReadAsync(server, first.NextCursor)).ResetReason);
    }

    [Fact]
    public async Task UidCursorKeepsWorkingWhenTheServerGainsExtensions() {
        await using var server = new LoopbackImapFolder();
        server.Add("message");
        var first = await ReadAsync(server);

        server.Extensions = "ENABLE CONDSTORE QRESYNC";
        server.Expunge(1);
        var second = await ReadAsync(server, first.NextCursor);

        Assert.Equal(new[] { "-1" }, Describe(second));
        Assert.Equal("durable-uid", second.CursorKind);
    }

    [Fact]
    public async Task CursorFromAnotherAccountOrInvalidCursorIsRefused() {
        await using var server = new LoopbackImapFolder();
        server.Add("message");
        var first = await ReadAsync(server);

        var other = await Assert.ThrowsAsync<ArgumentException>(() => ReadAsync(server, first.NextCursor, userName: "other@example.test"));
        Assert.Contains("different account or folder", other.Message);
        foreach (var cursor in new[] { "not-a-cursor", "imap-v1.e30", first.NextCursor!.Substring(0, first.NextCursor.Length - 6) }) {
            var invalid = await Assert.ThrowsAsync<ArgumentException>(() => ReadAsync(server, cursor));
            Assert.Contains("cursor is invalid", invalid.Message);
        }
    }

    private static string[] Describe(MailChangeFeedResult result) => result.Changes
        .Select(change => change.Kind == MailChangeKind.Delete ? "-" + change.MessageId : $"+{change.MessageId}[{string.Join(" ", change.Flags!)}]")
        .ToArray();

    private static async Task<MailChangeFeedResult> ReadAsync(
        LoopbackImapFolder server, string? cursor = null, int max = 100, string userName = "user@example.test") {
        var profiles = new InMemoryMailProfileStore();
        await profiles.SaveAsync(new MailProfile {
            Id = "imap",
            DisplayName = "IMAP",
            Kind = MailProfileKind.Imap,
            Settings = new Dictionary<string, string> {
                [MailProfileSettingsKeys.Server] = "127.0.0.1",
                [MailProfileSettingsKeys.UserName] = userName
            }
        });
        var secrets = new InMemoryMailSecretStore();
        await secrets.SetSecretAsync("imap", MailSecretNames.Password, "password");
        var service = new MailChangeFeedService(
            profiles,
            new ImapSessionFactory(secrets, async (_, cancellationToken) => {
                var client = new ImapClient { Timeout = 10000 };
                await client.ConnectAsync("127.0.0.1", server.Port, SecureSocketOptions.None, cancellationToken);
                return client;
            }),
            new GraphSessionFactory(secrets),
            new GmailSessionFactory(secrets));
        return await service.GetChangesAsync(new MailChangeFeedRequest { ProfileId = "imap", Cursor = cursor, MaxChanges = max });
    }
}
