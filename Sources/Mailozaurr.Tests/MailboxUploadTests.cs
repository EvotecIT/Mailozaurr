using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mailozaurr.MailboxUpload;
using OfficeIMO.Email;
using OfficeIMO.Email.Store;

namespace Mailozaurr.Tests;

public sealed class MailboxUploadTests : IDisposable {
    private const string Signed = "Received: from a by b; Thu, 2 Jan 2020 10:00:00 +0200\nFrom: a@example.test\nSubject:  Signed \nX-Folded: one\n\ttwo\nMessage-ID: <signed@example.test>\n" +
        "Date: Thu, 2 Jan 2020 09:59:00 +0200\nMIME-Version: 1.0\nContent-type: multipart/signed; protocol=\"application/pgp-signature\";\n boundary=\"x\"\n\n" +
        "Preamble\n--x\ncontent-type: text/plain\n\nBody  \n.dot\n\n--x  \nContent-Type: application/pgp-signature\n\n-----BEGIN PGP SIGNATURE-----\nAAAA\n-----END PGP SIGNATURE-----\n--x--\nEpilogue\n";

    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData(Signed)]
    [InlineData("Subject: Open\nMIME-Version: 1.0\nContent-Type: multipart/mixed; boundary=x\n\n--x\nContent-Type: multipart/mixed; boundary=x\n\n--x\n\nno end")]
    [InlineData("Content-Type: text/plain\nSubject: No body\nTo: undisclosed-recipients:;\n\n")]
    [InlineData("Subject: =?utf-8?q?a?=  =?utf-8?Q?b?=\nX-Empty:\nContent-Type: message/rfc822\n\nSubject: inner\n\nx\n\n\n")]
    public async Task StoredBytesArriveUnchanged(string text) {
        // An mbox file and an IMAP append end each message with a line end.
        string line = text.EndsWith("\n") ? string.Empty : "\n";
        string[] files = { Write("crlf.eml", text.Replace("\n", "\r\n")), Write("lf.eml", text), Write("mail.mbox", $"From a@example.test Thu Jan  2 08:00:00 2020\n{text}{line}\n") };
        byte[] expected = Encoding.ASCII.GetBytes((text + line).Replace("\n", "\r\n"));
        await using var server = new LoopbackImapMailbox();

        var report = await UploadAsync(server, options => options.TargetFolder = "Old mail", files);

        Assert.True(report.IsSuccessful, string.Join("\n", report.Issues));
        Assert.Equal(2, server["Old mail"].Messages.Count);
        Assert.All(server["Old mail"].Messages, message => Assert.Equal(expected, message.Content));
        Assert.Equal(expected, Assert.Single(server["Old mail/mail"].Messages).Content);
    }

    [Fact]
    public async Task EmlxMessageArrivesUnchanged() {
        string file = Write("1.emlx", $"{Signed.Length}\n{Signed}<?xml version=\"1.0\"?><plist version=\"1.0\"><dict/></plist>");
        await using var server = new LoopbackImapMailbox();

        var report = await UploadAsync(server, null, file);

        Assert.True(report.IsSuccessful, string.Join("\n", report.Issues));
        Assert.Equal(Encoding.ASCII.GetBytes(Signed.Replace("\n", "\r\n")), Assert.Single(server.Folders.SelectMany(folder => folder.Messages)).Content);
    }

    [Theory]
    [InlineData(0, "a.msg", "b.oft")]
    [InlineData(1, "a.msg", "read.eml")]
    [InlineData(0, "notes.txt")]
    public async Task FilesThatADirectoryLeavesOutAreAFailure(int uploaded, params string[] files) {
        string source = Directory.CreateDirectory(Path.Combine(_folder, "source")).FullName;
        foreach (string file in files) File.WriteAllText(Path.Combine(source, file), "Subject: Message\r\n\r\nBody");
        await using var server = new LoopbackImapMailbox();

        var report = await UploadAsync(server, null, source);

        Assert.False(report.IsSuccessful);
        Assert.Equal(uploaded, report.ItemsUploaded);
        Assert.Equal(1, report.ItemsFailed);
        Assert.Equal(source, Assert.Single(report.Issues).SourcePath);
    }

    [Fact]
    public async Task ZimbraExportSkipsItsContacts() {
        string archive = Path.Combine(_folder, "export.tgz");
        using (var store = EmailStore.Open(CreatePst())) store.SaveAsZimbraArchive(archive, new EmailStoreFolderExportOptions { LossPolicy = OfficeIMO.OfficeLossPolicy.Report });
        await using var server = new LoopbackImapMailbox();

        var report = await UploadAsync(server, null, archive);

        Assert.True(report.IsSuccessful, string.Join("\n", report.Issues));
        Assert.Equal(6, report.ItemsUploaded);
        Assert.Equal(1, report.SkippedByReason[MailboxUploadSkipReason.NotMail]);
    }

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\n")]
    public async Task BinaryPartKeepsItsBytes(string newLine) {
        byte[] binary = { 0xFF, 10, 1, 13, 10, 2, 10, 10, 255 };
        string head = "Subject: Binary\nMIME-Version: 1.0\nContent-Type: application/octet-stream\nContent-Transfer-Encoding: binary\n\n".Replace("\n", newLine);
        string path = Path.Combine(_folder, "binary.eml");
        File.WriteAllBytes(path, Encoding.ASCII.GetBytes(head).Concat(binary).ToArray());
        var gmail = new FakeGmail();

        await gmail.UploadAsync(NewOptions(path));

        Assert.Contains(BitConverter.ToString(binary), BitConverter.ToString(Assert.Single(gmail.Inserted).Content));
    }

    [Fact]
    public async Task PstKeepsFoldersDatesAndState() {
        string pst = CreatePst();
        await using var server = new LoopbackImapMailbox('.', prefix: "INBOX.");
        server.AddFolder("INBOX.Gesendet", "\\Sent");
        server.AddFolder("INBOX.Trash");

        var plan = await new MailboxUploader(await TargetAsync(server), NewOptions(pst)).PlanAsync();

        Assert.True(plan.IsPlan);
        Assert.Equal(6, plan.ItemsPlanned);
        Assert.DoesNotContain(server.Commands, command => command.StartsWith("APPEND") || command.StartsWith("CREATE") || command.StartsWith("SUBSCRIBE"));
        Assert.False(File.Exists(Path.Combine(_folder, "journal")));

        var report = await UploadAsync(server, null, pst);

        Assert.True(report.IsSuccessful, string.Join("\n", report.Issues));
        Assert.Equal(6, report.ItemsUploaded);
        Assert.Equal(1, report.SkippedByReason[MailboxUploadSkipReason.NotMail]);
        Assert.Equal(plan.Folders.Select(folder => $"{folder.FolderPath}>{folder.TargetFolder}>{folder.IsNew}"), report.Folders.Select(folder => $"{folder.FolderPath}>{folder.TargetFolder}>{folder.IsNew}"));
        Assert.Equal(new[] { "INBOX.A_B.Sent: Not the sent folder", "INBOX.A_B: Nested", "INBOX.Gesendet: Sent", "INBOX.Trash: Deleted", "INBOX: Flagged", "INBOX: Plain" },
            server.Folders.SelectMany(folder => folder.Messages.Select(message => $"{folder.Name}: {message.Subject}")).OrderBy(text => text, StringComparer.Ordinal).ToArray());
        var flagged = server["INBOX"].Messages.Single(message => message.Subject == "Flagged");
        Assert.Equal(new[] { "Red_Category", "\\Answered", "\\Flagged" }, flagged.Flags.Split(' ').OrderBy(flag => flag, StringComparer.Ordinal));
        Assert.Equal(new DateTimeOffset(2019, 3, 4, 5, 6, 7, TimeSpan.Zero), DateTimeOffset.ParseExact(flagged.Date.Trim(), "d-MMM-yyyy HH:mm:ss zzz", CultureInfo.InvariantCulture).ToUniversalTime());
        Assert.Equal("\\Seen", server["INBOX"].Messages.Single(message => message.Subject == "Plain").Flags);

        var again = await UploadAsync(server, null, pst);

        Assert.True(again.Resumed);
        Assert.Equal(0, again.ItemsUploaded);
        Assert.Equal(6, again.SkippedByReason[MailboxUploadSkipReason.AlreadyUploaded]);
    }

    [Fact]
    public async Task FiltersSelectFoldersAndDates() {
        string pst = CreatePst();
        await using var server = new LoopbackImapMailbox();

        var report = await UploadAsync(server, options => {
            options.IncludeFolders.Add("Inbox");
            options.IncludeFolders.Add("A.B");
            options.ExcludeFolders.Add("*\\Sent");
            options.StartDate = new DateTimeOffset(2019, 3, 4, 5, 6, 7, TimeSpan.Zero);
            options.EndDate = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
            options.TargetFolder = "Old/2019";
        }, pst);

        Assert.Equal(new[] { "INBOX", "Old", "Old/2019", "Old/2019/Inbox" }, server.Folders.Select(folder => folder.Name));
        Assert.Equal("Flagged", Assert.Single(server["Old/2019/Inbox"].Messages).Subject);
        Assert.Equal(2, report.SkippedByReason[MailboxUploadSkipReason.OutsideDateRange]);
    }

    [Theory]
    [InlineData(LoopbackImapMailbox.DropBeforeStoring, true, "UIDPLUS")]
    [InlineData(LoopbackImapMailbox.DropAfterStoring, true, "UIDPLUS")]
    [InlineData(LoopbackImapMailbox.DropBeforeStoring, false, "UIDPLUS")]
    [InlineData(LoopbackImapMailbox.DropAfterStoring, false, "UIDPLUS")]
    [InlineData(LoopbackImapMailbox.DropBeforeStoring, true, "")]
    [InlineData(LoopbackImapMailbox.DropAfterStoring, true, "")]
    public async Task LostConnectionLeavesNoGapAndNoDuplicate(string drop, bool withId, string capabilities) {
        // The first two messages are equal except for their bodies, so a match on the first must not count for the second.
        string[] files = Enumerable.Range(1, 3).Select(number =>
            Write(number + ".eml", $"Subject: {number}\r\n{(withId ? $"Message-ID: <{Math.Max(number, 2)}@example.test>\r\n" : string.Empty)}\r\n{new string('x', number * 10)}\r\n")).ToArray();
        await using var server = new LoopbackImapMailbox(capabilities: capabilities);
        server["INBOX"].Add(File.ReadAllBytes(files[1]));
        server.OnAppend = (number, _) => number == 2 ? drop : null;

        // Without a way to reconnect, the run ends and the next one settles the message.
        var stopped = await UploadAsync(server, null, files);
        Assert.Equal((1, 1), (stopped.ItemsUploaded, stopped.ItemsUncertain));
        Assert.Contains("journal", stopped.StopReason);
        var continued = await UploadAsync(server, null, files);

        Assert.True(continued.IsSuccessful, string.Join("\n", continued.Issues));
        Assert.Equal(new[] { "2", "1", "2", "3" }, server["INBOX"].Messages.Select(message => message.Subject));

        // With one, a single run finishes.
        File.Delete(Path.Combine(_folder, "journal"));
        server.AddFolder("Second");
        server.OnAppend = (number, _) => number == 5 + (drop == LoopbackImapMailbox.DropBeforeStoring ? 1 : 0) ? drop : null;
        var target = new ImapMailboxUploadTarget(await server.ConnectAsync(), "joe", _ => server.ConnectAsync());
        var options = NewOptions(files);
        options.TargetFolder = "Second";
        var report = await new MailboxUploader(target, options) { RetryDelayMilliseconds = 0 }.UploadAsync();

        Assert.True(report.IsSuccessful, string.Join("\n", report.Issues));
        Assert.Equal(3, report.ItemsUploaded);
        Assert.Equal(new[] { "1", "2", "3" }, server["Second"].Messages.Select(message => message.Subject));
    }

    [Theory]
    [InlineData("Subject: No id\r\n\r\nx\r\n", "Subject: Other\r\n\r\nx\r\n")]
    [InlineData("Message-ID: <1@example.test>\r\n\r\nx\r\n", "Message-ID: <1@example.test>\r\n\r\nchanged\r\n")]
    [InlineData("Message-ID: <1@example.test>\r\n\r\nx\r\n", "Subject: No id\r\n\r\nx\r\n")]
    [InlineData("Subject: Moved\r\n\r\nx\r\n", null)]
    public async Task MessageThatCannotBeSettledIsReportedAndNotUploadedAgain(string content, string? other) {
        string file = Write("1.eml", content);
        await using var server = new LoopbackImapMailbox();
        server.OnAppend = (_, _) => {
            // Another program changes the folder at the same moment: other mail arrives, or this message arrives and is moved away.
            server["INBOX"].Add(Encoding.ASCII.GetBytes(other ?? content));
            if (other == null) server["INBOX"].Messages.Clear();
            return LoopbackImapMailbox.DropBeforeStoring;
        };

        await UploadAsync(server, null, file);
        for (int run = 0; run < 2; run++) {
            var report = await UploadAsync(server, null, file);

            Assert.False(report.IsSuccessful);
            Assert.Equal(MailboxUploadIssueKind.Uncertain, Assert.Single(report.Issues).Kind);
        }
        Assert.Single(server.Commands, command => command.StartsWith("APPEND"));
    }

    [Fact]
    public async Task RefusedSearchKeepsTheAttempt() {
        string file = Write("1.eml", "Subject: 1\r\nMessage-ID: <1@example.test>\r\n\r\n");
        await using var server = new LoopbackImapMailbox();
        server.OnAppend = (_, _) => LoopbackImapMailbox.DropAfterStoring;
        await UploadAsync(server, null, file);

        server.OnCommand = command => command.StartsWith("UID FETCH") ? "NO not now" : null;
        var refused = await UploadAsync(server, null, file);
        Assert.Contains("not now", Assert.Single(refused.Issues, issue => issue.Kind == MailboxUploadIssueKind.Uncertain).Message);

        server.OnCommand = null;
        Assert.Equal(1, (await UploadAsync(server, null, file)).SkippedByReason[MailboxUploadSkipReason.AlreadyUploaded]);
        Assert.Single(server["INBOX"].Messages);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(LoopbackImapMailbox.DropAfterStoring)]
    public async Task StoredCopyConfirmsOnlyOneOfTwoEqualMessages(string? secondUpload) {
        string[] files = { Write("1.eml", "Subject: Twin\r\n\r\n"), Write("2.eml", "Subject: Twin\r\n\r\n") };
        await using var server = new LoopbackImapMailbox();
        server.OnAppend = (number, _) => {
            if (number > 1) return secondUpload;
            server["INBOX"].Add(Encoding.ASCII.GetBytes("Subject: Other mail\r\n\r\n"));
            return LoopbackImapMailbox.DropBeforeStoring;
        };
        var target = new ImapMailboxUploadTarget(await server.ConnectAsync(), "joe", _ => server.ConnectAsync());

        var first = await new MailboxUploader(target, NewOptions(files)) { RetryDelayMilliseconds = 0 }.UploadAsync();
        var second = await UploadAsync(server, null, files);

        Assert.Equal((1, 1), (first.ItemsUploaded, first.ItemsUncertain));
        Assert.Equal((1, 1), (second.ItemsSkipped, second.ItemsUncertain));
    }

    [Fact]
    public async Task EqualMessageInAnotherFolderDoesNotMakeAnUploadUncertain() {
        const string content = "Subject: Twin\n\nx\n";
        string[] files = { Write("One.mbox", $"From a Thu Jan  2 08:00:00 2020\n{content}\n"), Write("Two.mbox", $"From a Thu Jan  2 08:00:00 2020\n{content}\n") };
        await using var server = new LoopbackImapMailbox(capabilities: "NAMESPACE");
        server.OnAppend = (number, _) => number == 1 ? LoopbackImapMailbox.DropAfterStoring : null;
        // The first search is refused, so the message is still open when the equal one is uploaded.
        bool refuse = true;
        server.OnCommand = command => refuse && command.StartsWith("UID FETCH") ? "NO not now" : null;
        var target = new ImapMailboxUploadTarget(await server.ConnectAsync(), "joe", _ => server.ConnectAsync());
        var first = await new MailboxUploader(target, NewOptions(files)) { RetryDelayMilliseconds = 0 }.UploadAsync();
        refuse = false;

        var second = await UploadAsync(server, null, files);

        Assert.Equal((1, 1), (first.ItemsUploaded, first.ItemsUncertain));
        Assert.Equal((2, 0), (second.ItemsSkipped, second.ItemsUncertain));
    }

    [Fact]
    public async Task InterruptedUploadsStoreEveryMessageOnceOrReportIt() {
        for (int seed = 0; seed < 40; seed++) {
            var random = new Random(seed);
            bool quiet = seed % 4 == 0;
            string folder = Directory.CreateDirectory(Path.Combine(_folder, "run" + seed)).FullName;
            // Some messages are equal, some share a Message-ID and some have none.
            var files = Enumerable.Range(0, 8).ToDictionary(number => Path.Combine(folder, number + ".eml"), number => (number % 4) switch {
                0 => "Subject: twin\r\n\r\nsame\r\n",
                1 => $"Subject: shared\r\nMessage-ID: <shared@example.test>\r\n\r\n{number}\r\n",
                2 => $"Subject: none\r\n\r\n{number}",
                _ => $"Subject: own\r\nMessage-ID: <{number}@example.test>\r\n\r\n\r\n"
            });
            foreach (var file in files) File.WriteAllText(file.Key, file.Value, Encoding.ASCII);
            await using var server = new LoopbackImapMailbox(capabilities: random.Next(2) == 0 ? "UIDPLUS" : "");
            int faults = 12;
            bool Fault(int chance) => faults > 0 && random.Next(chance) == 0 && faults-- > 0;
            void AddOther() {
                if (quiet || random.Next(3) != 0) return;
                string id = random.Next(3) switch { 0 => "Message-ID: <shared@example.test>\r\n", 1 => $"Message-ID: <{Guid.NewGuid():N}@example.test>\r\n", _ => string.Empty };
                server["INBOX"].Add(Encoding.ASCII.GetBytes($"Subject: other\r\n{id}\r\n{random.Next(10)}\r\n"));
            }
            server.OnCommand = command => Regex.IsMatch(command, "^(STATUS|SELECT|NOOP|UID)") && Fault(12) ? LoopbackImapMailbox.DropBeforeStoring : null;
            server.OnAppend = (_, _) => {
                AddOther();
                return !Fault(3) ? null : random.Next(2) == 0 ? LoopbackImapMailbox.DropBeforeStoring : LoopbackImapMailbox.DropAfterStoring;
            };
            string journal = Path.Combine(folder, "journal");
            MailboxUploadReport report;
            int runs = 0;
            do {
                Assert.True(++runs < 50, $"Seed {seed} does not finish.");
                var options = new MailboxUploadOptions { JournalPath = journal };
                foreach (string file in files.Keys) options.SourcePaths.Add(file);
                var target = new ImapMailboxUploadTarget(await server.ConnectAsync(), "joe", random.Next(2) == 0 ? _ => server.ConnectAsync() : null);
                report = await new MailboxUploader(target, options) { RetryDelayMilliseconds = 0 }.UploadAsync();
                AddOther();
                // A crash can lose the end of the record that a message was uploaded, but not that its upload began.
                string[] lines = File.ReadAllLines(journal);
                if (lines.Last().Contains("\"uploaded\"") && Fault(2)) File.WriteAllText(journal, string.Join("\n", lines.Take(lines.Length - 1)) + "\n" + lines.Last().Substring(0, random.Next(lines.Last().Length)));
                else if (report.StopReason == null) break;
            } while (true);

            Assert.Equal(files.Count, report.ItemsUploaded + report.ItemsSkipped + report.ItemsUncertain);
            // Without other programs and with ids from the server, nothing is left to guess.
            if (quiet && server.Capabilities == "UIDPLUS") Assert.Equal(0, report.ItemsUncertain);
            foreach (var group in files.GroupBy(file => file.Value)) {
                int uncertain = report.Issues.Count(issue => issue.Kind == MailboxUploadIssueKind.Uncertain && group.Any(file => file.Key == issue.SourcePath));
                int stored = server["INBOX"].Messages.Count(message => Encoding.ASCII.GetString(message.Content) == (group.Key.EndsWith("\n") ? group.Key : group.Key + "\r\n"));
                Assert.True(stored >= group.Count() - uncertain && stored <= group.Count(), $"Seed {seed}: {stored} copies of {group.Count()} with {uncertain} uncertain:\n{group.Key}\n{File.ReadAllText(journal)}");
            }
        }
    }

    [Theory]
    [InlineData("INBOX/Sent", "INBOX/Sent")]
    [InlineData("INBOX/Other", "Sent")]
    public async Task StandardFolderBelowTheInboxIsUsed(string existing, string expected) {
        string mbox = Write("Sent.mbox", "From a Thu Jan  2 08:00:00 2020\nSubject: 1\n\nx\n");
        await using var server = new LoopbackImapMailbox(capabilities: "NAMESPACE UIDPLUS");
        server.AddFolder(existing);

        await UploadAsync(server, null, mbox);

        Assert.Single(server[expected].Messages);
    }

    [Theory]
    [InlineData("Work", null, "Work")]
    [InlineData("Inbox", null, "Root")]
    [InlineData(null, "*", "")]
    [InlineData(null, "Work", "Root")]
    public async Task FolderFiltersCoverMessagesAtTheTopOfAStore(string? include, string? exclude, string expected) {
        string maildir = Directory.CreateDirectory(Path.Combine(_folder, "maildir")).FullName;
        foreach (string name in new[] { "cur", "new", "tmp", ".Work/cur", ".Work/new" }) Directory.CreateDirectory(Path.Combine(maildir, name));
        File.WriteAllText(Path.Combine(maildir, "new", "1.host"), "Subject: Root\n\nx\n");
        File.WriteAllText(Path.Combine(maildir, ".Work", "cur", "2.host"), "Subject: Work\n\nx\n");
        await using var server = new LoopbackImapMailbox();

        await UploadAsync(server, options => {
            if (include != null) options.IncludeFolders.Add(include);
            if (exclude != null) options.ExcludeFolders.Add(exclude);
        }, maildir);

        Assert.Equal(expected, string.Join(",", server.Folders.SelectMany(folder => folder.Messages).Select(message => message.Subject)));
    }

    [Fact]
    public async Task SkipExistingComparesTheWholeMessageId() {
        string[] files = { Write("1.eml", "Subject: 1\r\nMessage-ID: <1@example.test>\r\n\r\n"), Write("2.eml", "Subject: 2\r\nMessage-ID: <2@example.test>\r\n\r\n") };
        await using var server = new LoopbackImapMailbox();
        server["INBOX"].Add(Encoding.ASCII.GetBytes("Subject: Longer id\r\nMessage-ID: <11@example.test>\r\n\r\n"));
        server["INBOX"].Add(File.ReadAllBytes(files[1]));

        var report = await UploadAsync(server, options => options.SkipExisting = true, files);

        Assert.Equal(new[] { "Longer id", "2", "1" }, server["INBOX"].Messages.Select(message => message.Subject));
        Assert.Equal(1, report.SkippedByReason[MailboxUploadSkipReason.AlreadyInFolder]);
    }

    [Theory]
    [InlineData("NO [OVERQUOTA] full")]
    [InlineData("NO Quota exceeded")]
    public async Task FullMailboxStopsTheUploadUntilThereIsRoom(string answer) {
        string[] files = Enumerable.Range(1, 3).Select(number => Write(number + ".eml", $"Subject: {number}\r\n\r\n")).ToArray();
        await using var server = new LoopbackImapMailbox();
        server.OnAppend = (number, _) => number == 2 ? answer : null;

        var full = await UploadAsync(server, null, files);

        Assert.Equal((1, 1, 0), (full.ItemsUploaded, full.ItemsFailed, full.ItemsUncertain));
        Assert.Contains("mailbox is full", full.StopReason);
        // The server refused the message, so new mail that could be it doesn't matter.
        server["INBOX"].Add(Encoding.ASCII.GetBytes("Subject: Other\r\n\r\n"));
        Assert.Equal(2, (await UploadAsync(server, null, files)).ItemsUploaded);
        Assert.Equal(new[] { "1", "Other", "2", "3" }, server["INBOX"].Messages.Select(message => message.Subject));
    }

    [Fact]
    public async Task ServerLimitsAndRefusalsOnlyFailTheirMessage() {
        string[] files = { Write("1.eml", $"Subject: 1\r\n\r\n{new string('x', 500)}"), Write("2.eml", "Subject: 2\r\n\r\n"), Write("3.eml", "Subject: 3\r\n\r\n"), Write("4.eml", "Subject: 4\r\n\r\n"), Write("5.eml", "") };
        await using var server = new LoopbackImapMailbox(capabilities: "UIDPLUS APPENDLIMIT=200");
        server.OnAppend = (number, _) => number switch {
            1 => "NO invalid message",
            // Exchange Online tells how long to wait.
            2 => "NO Request is throttled. Suggested Backoff Time: 5 milliseconds",
            _ => null
        };

        var report = await UploadAsync(server, null, files);

        Assert.Equal(new[] { "3", "4" }, server["INBOX"].Messages.Select(message => message.Subject));
        Assert.Null(report.StopReason);
        Assert.Equal(3, report.ItemsFailed);
        Assert.Contains("200", report.Issues[0].Message);
        Assert.Contains("invalid message", report.Issues[1].Message);
    }

    [Theory]
    [InlineData("Thu Jan  2 08:00:00 +0200 2020", "+0200")]
    [InlineData("Thu Jan  2 08:00:00 2020", "+0000")]
    public async Task MboxAndMaildirKeepTheirState(string separatorDate, string zone) {
        string mbox = Write("Sent", $"From a@example.test {separatorDate}\nX-Mozilla-Status: 0006\nSubject: Thunderbird\n\n>From the start\n\nFrom a Thu Jan  2 08:00:00 2020\nX-Mozilla-Status: 0008\nSubject: Expunged\n\nx\n\n");
        string maildir = Directory.CreateDirectory(Path.Combine(_folder, "maildir")).FullName;
        foreach (string name in new[] { "cur", "new", "tmp", ".Work/cur", ".Work/new" }) Directory.CreateDirectory(Path.Combine(maildir, name));
        File.WriteAllText(Path.Combine(maildir, "new", "1.host"), "Subject: Root\n\nx\n");
        File.WriteAllText(Path.Combine(maildir, ".Work", "cur", "2.host"), "Subject: Work\n\nx\n");
        await using var server = new LoopbackImapMailbox();

        var report = await UploadAsync(server, null, mbox, maildir);

        Assert.True(report.IsSuccessful, string.Join("\n", report.Issues));
        var sent = Assert.Single(server["Sent"].Messages);
        Assert.EndsWith("\r\n\r\nFrom the start\r\n", Encoding.ASCII.GetString(sent.Content));
        Assert.Equal(new[] { "\\Answered", "\\Flagged" }, sent.Flags.Split(' ').OrderBy(flag => flag, StringComparer.Ordinal));
        Assert.Equal("2-Jan-2020 08:00:00 " + zone, sent.Date.Trim().TrimStart('0'));
        Assert.Equal(1, report.SkippedByReason[MailboxUploadSkipReason.Deleted]);
        Assert.Equal("Root", Assert.Single(server["INBOX"].Messages).Subject);
        Assert.Equal("Work", Assert.Single(server["Work"].Messages).Subject);
    }

    [Fact]
    public async Task OutlookFileKeepsItsSignedPart() {
        string entity = "Content-Type: multipart/signed; boundary=\"b\"; micalg=sha-256; protocol=\"application/pkcs7-signature\"\r\n\r\n--b\r\nContent-Type: text/plain\r\n\r\nSIGNED-TEXT  \r\n--b\r\n" +
            "Content-Type: application/pkcs7-signature; name=smime.p7s\r\nContent-Transfer-Encoding: base64\r\n\r\nAAAA\r\n--b--\r\n";
        var document = EmailDocument.Create();
        document.MessageClass = "IPM.Note.SMIME.MultipartSigned";
        document.Subject = "Signed";
        document.ReceivedDate = new DateTimeOffset(2018, 1, 2, 3, 4, 5, TimeSpan.Zero);
        document.AddAttachment(new EmailAttachment { FileName = "smime.p7m", ContentType = "multipart/signed", Content = Encoding.ASCII.GetBytes(entity), Length = entity.Length });
        string path = Path.Combine(_folder, "signed.msg");
        document.Save(path, new EmailSaveOptions { Format = EmailFileFormat.OutlookMsg });
        await using var server = new LoopbackImapMailbox();

        var report = await UploadAsync(server, null, path);

        Assert.True(report.IsSuccessful, string.Join("\n", report.Issues));
        string stored = Encoding.ASCII.GetString(Assert.Single(server["INBOX"].Messages).Content);
        Assert.Contains(entity.Substring(entity.IndexOf("--b\r\n", StringComparison.Ordinal)), stored);
        Assert.Contains("Date: Tue, 02 Jan 2018 03:04:05 +0000\r\n", stored);
    }

    [Fact]
    public async Task JournalIsOnlyUsedForItsOwnMailbox() {
        string file = Write("1.eml", "Subject: 1\r\n\r\n");
        string journal = Path.Combine(_folder, "journal");
        await using var server = new LoopbackImapMailbox();
        await UploadAsync(server, null, file);
        string saved = File.ReadAllText(journal);

        var other = new MailboxUploader(new ImapMailboxUploadTarget(await server.ConnectAsync(), "ann"), NewOptions(file));
        Assert.Contains("'joe'", (await Assert.ThrowsAsync<InvalidDataException>(() => other.UploadAsync())).Message);
        Assert.Equal(saved, File.ReadAllText(journal));

        // A line that was cut off by a crash is dropped, and the upload before it is looked up.
        File.WriteAllText(journal, saved.Substring(0, saved.Length - 5));
        Assert.Equal(1, (await UploadAsync(server, null, file)).SkippedByReason[MailboxUploadSkipReason.AlreadyUploaded]);
        Assert.Single(server["INBOX"].Messages);

        // Only one upload at a time can use a journal.
        string second = Write("2.eml", "Subject: 2\r\n\r\n");
        Exception? refused = null;
        server.OnAppend = (_, _) => {
            server.OnAppend = null;
            refused = Record.ExceptionAsync(() => UploadAsync(server, null, file, second)).GetAwaiter().GetResult();
            return null;
        };
        Assert.Equal(1, (await UploadAsync(server, null, file, second)).ItemsUploaded);
        Assert.Contains("Another upload", Assert.IsType<IOException>(refused).Message);
        Assert.Equal(2, server["INBOX"].Messages.Count);

        File.WriteAllText(journal, "my notes\n");
        await Assert.ThrowsAsync<InvalidDataException>(() => UploadAsync(server, null, file));
        Assert.Equal("my notes\n", File.ReadAllText(journal));
    }

    [Fact]
    public async Task GmailInsertsTheBytesWithLabels() {
        string pst = CreatePst();
        string eml = Write("signed.eml", Signed.Replace("\n", "\r\n"));
        var gmail = new FakeGmail();

        var report = await gmail.UploadAsync(NewOptions(eml, pst));

        Assert.True(report.IsSuccessful, string.Join("\n", report.Issues));
        Assert.All(gmail.Requests.Where(request => request.StartsWith("POST")), request => Assert.Matches("^POST (/upload/gmail/v1/users/me/messages\\?|/gmail/v1/users/me/labels$)", request));
        Assert.All(gmail.Requests.Where(request => request.Contains("/upload/")), request => Assert.Contains("internalDateSource=dateHeader", request));
        Assert.Equal(Signed.Replace("\n", "\r\n"), Encoding.ASCII.GetString(gmail.Inserted[0].Content));
        Assert.Equal(new[] { "INBOX", "INBOX,Red Category,STARRED,UNREAD", "INBOX", "SENT", "A.B", "A.B/Sent", "TRASH" }, gmail.Inserted.Select(gmail.GetLabels));
        Assert.Contains(report.Notes, note => note.Key.Contains("answered"));
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, true, "")]
    [InlineData(HttpStatusCode.ServiceUnavailable, false, "")]
    [InlineData((HttpStatusCode)429, false, "")]
    [InlineData(HttpStatusCode.Forbidden, false, "{\"error\":{\"errors\":[{\"reason\":\"userRateLimitExceeded\"}]}}")]
    [InlineData(HttpStatusCode.Unauthorized, false, "")]
    public async Task GmailFailureIsRetriedWithoutDuplicates(HttpStatusCode status, bool stored, string content) {
        string[] files = Enumerable.Range(1, 3).Select(number => Write(number + ".eml", $"Subject: {number}\r\nMessage-ID: <same@example.test>\r\n\r\n{number}\r\n")).ToArray();
        var gmail = new FakeGmail { OnInsert = number => number == 2 ? (status, stored, content) : null };

        var report = await gmail.UploadAsync(NewOptions(files));

        Assert.True(report.IsSuccessful, string.Join("\n", report.Issues));
        Assert.Equal(new[] { "1", "2", "3" }, gmail.Inserted.Select(message => Encoding.ASCII.GetString(message.Content).TrimEnd().Last().ToString()));
    }

    [Theory]
    [InlineData("INBOX", 0, true)]
    [InlineData("INBOX", 1, false)]
    [InlineData("Label_9", 0, false)]
    [InlineData("INBOX", 0, false, true)]
    public async Task GmailOnlyConfirmsTheSameMessageInTheTargetLabel(string label, int cut, bool found, bool expired = false) {
        string file = Write("1.eml", "Subject: 1\r\nMessage-ID: <1@example.test>\r\n\r\n12\r\n");
        byte[] content = File.ReadAllBytes(file);
        var gmail = new FakeGmail { HistoryExpired = expired };
        gmail.OnInsert = _ => {
            // Another program adds a message at the same moment.
            gmail.Inserted.Add(("other", content.Take(content.Length - cut).ToArray(), new[] { label }));
            return (HttpStatusCode.ServiceUnavailable, false, "");
        };

        var report = await gmail.UploadAsync(NewOptions(file));
        Assert.Equal((found ? 1 : 0, found ? 0 : 1), (report.ItemsUploaded, report.ItemsUncertain));
        var again = await gmail.UploadAsync(NewOptions(file));

        Assert.Equal((found ? 1 : 0, found ? 0 : 1), (again.ItemsSkipped, again.ItemsUncertain));
        Assert.Single(gmail.Requests, request => request.Contains("/upload/"));
    }

    [Fact]
    public async Task GmailClientInDryRunModeOnlyPlans() {
        string file = Write("1.eml", "Subject: 1\r\n\r\n");
        var gmail = new FakeGmail();

        var simulated = await gmail.UploadAsync(NewOptions(file), dryRun: true);

        Assert.Equal((true, 1, 0), (simulated.IsPlan, simulated.ItemsPlanned, simulated.ItemsUploaded));
        Assert.Equal(1, (await gmail.UploadAsync(NewOptions(file))).ItemsUploaded);
    }

    [Fact]
    public async Task GmailStopsWithoutAccessAndUsesOwnLabelWhenItsLabelIsRefused() {
        string sent = Write("Sent.mbox", "From a Thu Jan  2 08:00:00 2020\nSubject: 1\n\nx\n\nFrom a Thu Jan  2 08:00:00 2020\nSubject: 2\n\nx\n");
        var refused = new FakeGmail { RefusedLabel = "SENT" };

        Assert.Equal(2, (await refused.UploadAsync(NewOptions(sent))).ItemsUploaded);
        Assert.All(refused.Inserted, message => Assert.Equal("Sent (uploaded)", refused.GetLabels(message)));

        File.Delete(Path.Combine(_folder, "journal"));
        var denied = new FakeGmail { OnInsert = _ => (HttpStatusCode.Forbidden, false, "insufficientPermissions") };
        var report = await denied.UploadAsync(NewOptions(sent));

        Assert.Contains("insufficientPermissions", report.StopReason);
        Assert.Equal(1, report.ItemsFailed);
    }

    private string Write(string name, string content) {
        string path = Path.Combine(_folder, name);
        File.WriteAllText(path, content, Encoding.ASCII);
        return path;
    }

    private MailboxUploadOptions NewOptions(params string[] sources) {
        var options = new MailboxUploadOptions { JournalPath = Path.Combine(_folder, "journal") };
        foreach (string source in sources) options.SourcePaths.Add(source);
        return options;
    }

    private static async Task<ImapMailboxUploadTarget> TargetAsync(LoopbackImapMailbox server) => new(await server.ConnectAsync(), "joe");

    private async Task<MailboxUploadReport> UploadAsync(LoopbackImapMailbox server, Action<MailboxUploadOptions>? configure, params string[] sources) {
        var options = NewOptions(sources);
        configure?.Invoke(options);
        return await new MailboxUploader(await TargetAsync(server), options) { RetryDelayMilliseconds = 0 }.UploadAsync();
    }

    private string CreatePst() => MailboxUploadSamples.CreatePst(Path.Combine(_folder, "archive.pst"));

    /// <summary>Answers the Gmail requests of an upload from memory.</summary>
    private sealed class FakeGmail : HttpMessageHandler {
        private readonly List<(string Id, string Name)> _labels = new();
        private int _inserts;

        internal List<string> Requests { get; } = new();
        internal List<(string Id, byte[] Content, string[] Labels)> Inserted { get; } = new();
        internal Func<int, (HttpStatusCode Status, bool Stored, string Content)?>? OnInsert { get; set; }
        internal string? RefusedLabel { get; set; }
        internal bool HistoryExpired { get; set; }

        internal string GetLabels((string Id, byte[] Content, string[] Labels) message) =>
            string.Join(",", message.Labels.Select(id => _labels.Where(label => label.Id == id).Select(label => label.Name).FirstOrDefault() ?? id).OrderBy(name => name, StringComparer.Ordinal));

        internal async Task<MailboxUploadReport> UploadAsync(MailboxUploadOptions options, bool dryRun = false) {
            using var client = new GmailApiClient(new HttpClient(this, disposeHandler: false), credential: new OAuthCredential { UserName = "joe", AccessToken = "test-only", ExpiresOn = DateTimeOffset.MaxValue }) { DryRun = dryRun };
            return await new MailboxUploader(new GmailMailboxUploadTarget(client), options) { RetryDelayMilliseconds = 0 }.UploadAsync();
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            string path = request.RequestUri!.AbsolutePath, method = request.Method.Method;
            Requests.Add($"{method} {request.RequestUri.PathAndQuery}");
            if (path.EndsWith("/profile")) return Json($"{{\"emailAddress\":\"joe@example.test\",\"historyId\":\"{100 + Inserted.Count}\"}}");
            if (path.EndsWith("/labels") && method == "GET") return Json("{\"labels\":[{\"id\":\"INBOX\",\"name\":\"INBOX\",\"type\":\"system\"}]}");
            if (path.EndsWith("/labels")) {
                using var label = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
                _labels.Add(($"Label_{_labels.Count}", label.RootElement.GetProperty("name").GetString()!));
                return Json(JsonSerializer.Serialize(new { id = _labels.Last().Id, name = _labels.Last().Name }));
            }
            if (path.EndsWith("/history")) {
                if (HistoryExpired) return Json("{}", HttpStatusCode.NotFound);
                int start = int.Parse(Regex.Match(request.RequestUri.Query, "startHistoryId=(\\d+)").Groups[1].Value) - 100;
                return Json(JsonSerializer.Serialize(new { history = Inserted.Skip(start).Select(message => new { messagesAdded = new[] { new { message = new { id = message.Id } } } }) }));
            }
            if (path.Contains("/messages/")) {
                string id = path.Substring(path.LastIndexOf('/') + 1);
                var stored = Inserted.Single(item => item.Id == id);
                if (request.RequestUri.Query.Contains("format=raw")) return Json(JsonSerializer.Serialize(new { id, raw = Convert.ToBase64String(stored.Content).TrimEnd('=').Replace('+', '-').Replace('/', '_') }));
                using var message = MimeKit.MimeMessage.Load(new MemoryStream(stored.Content));
                return Json(JsonSerializer.Serialize(new { id, labelIds = stored.Labels, payload = new { headers = new[] { new { name = "Message-Id", value = message.Headers["Message-ID"] } } } }));
            }
            byte[] body = await request.Content!.ReadAsByteArrayAsync();
            string boundary = request.Content.Headers.ContentType!.Parameters.Single(parameter => parameter.Name == "boundary").Value!.Trim('"');
            string text = Encoding.GetEncoding("iso-8859-1").GetString(body);
            string[] parts = text.Split(new[] { "--" + boundary }, StringSplitOptions.None);
            using var metadata = JsonDocument.Parse(parts[1].Substring(parts[1].IndexOf("\r\n\r\n", StringComparison.Ordinal)));
            string[] labels = metadata.RootElement.GetProperty("labelIds").EnumerateArray().Select(label => label.GetString()!).ToArray();
            if (labels.Contains(RefusedLabel)) return Json("{\"error\":{\"message\":\"Invalid label: SENT\"}}", HttpStatusCode.BadRequest);
            string content = parts[2].Substring(parts[2].IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4);
            var failure = OnInsert?.Invoke(++_inserts);
            if (failure == null || failure.Value.Stored) Inserted.Add(($"m{_inserts}", Encoding.GetEncoding("iso-8859-1").GetBytes(content.Substring(0, content.Length - 2)), labels));
            return failure == null ? Json($"{{\"id\":\"m{_inserts}\"}}") : Json(failure.Value.Content, failure.Value.Status);
        }

        private static HttpResponseMessage Json(string content, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(content, Encoding.UTF8, "application/json") };
    }
}

internal static class MailboxUploadSamples {
    /// <summary>A PST with six messages in five folders and one contact.</summary>
    internal static string CreatePst(string path) {
        using var writer = EmailStorePstWriter.Create(path);
        var inbox = writer.AddFolder("Inbox", EmailStoreSpecialFolderKind.Inbox);
        var sent = writer.AddFolder("Sent Items", EmailStoreSpecialFolderKind.SentItems);
        var custom = writer.AddFolder("A.B");
        var nested = writer.AddFolder("Sent", custom);
        var flagged = Message("Flagged", new DateTimeOffset(2019, 3, 4, 5, 6, 7, TimeSpan.Zero));
        flagged.MessageMetadata.IsRead = false;
        flagged.MessageMetadata.FollowUp.Status = OutlookFollowUpStatus.Flagged;
        flagged.MessageMetadata.Categories.Add("Red Category");
        flagged.Mapi.Set(new MapiPropertyKey<int>("PidTagLastVerbExecuted", 0x1081, MapiPropertyType.Integer32), 102);
        writer.AddItem(inbox, flagged);
        writer.AddItem(inbox, Message("Plain", new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        writer.AddItem(sent, Message("Sent", new DateTimeOffset(2019, 5, 1, 0, 0, 0, TimeSpan.Zero)));
        writer.AddItem(custom, Message("Nested", new DateTimeOffset(2018, 5, 1, 0, 0, 0, TimeSpan.Zero)));
        writer.AddItem(nested, Message("Not the sent folder", new DateTimeOffset(2019, 5, 1, 0, 0, 0, TimeSpan.Zero)));
        writer.AddItem(writer.AddFolder("Trash"), Message("Deleted", new DateTimeOffset(2019, 5, 1, 0, 0, 0, TimeSpan.Zero)));
        var contact = EmailDocument.Create();
        contact.OutlookItemKind = OutlookItemKind.Contact;
        contact.MessageClass = "IPM.Contact";
        contact.Subject = "Ann";
        writer.AddItem(writer.AddFolder("Contacts", EmailStoreSpecialFolderKind.Contacts), contact);
        writer.Complete();
        return path;
    }

    private static EmailDocument Message(string subject, DateTimeOffset received) {
        var document = EmailDocument.Create();
        document.Subject = subject;
        document.MessageId = $"<{Guid.NewGuid():N}@example.test>";
        document.From = new EmailAddress("author@example.test");
        document.AddRecipient(EmailRecipientKind.To, new EmailAddress("joe@example.test"));
        document.Body.Text = "Text of " + subject;
        document.ReceivedDate = received;
        document.Date = received.AddMinutes(-1);
        document.MessageMetadata.IsRead = true;
        return document;
    }
}
