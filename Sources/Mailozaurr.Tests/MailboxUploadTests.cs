using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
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
        byte[] expected = Encoding.ASCII.GetBytes(text.Replace("\n", "\r\n"));
        string[] files = { Write("crlf.eml", text.Replace("\n", "\r\n")), Write("lf.eml", text), Write("mail.mbox", $"From a@example.test Thu Jan  2 08:00:00 2020\n{text}\n") };
        await using var server = new LoopbackImapMailbox();

        var report = await UploadAsync(server, options => options.TargetFolder = "Old mail", files);

        Assert.True(report.IsSuccessful, string.Join("\n", report.Issues));
        var stored = server["Old mail"].Messages.Concat(server["Old mail/mail"].Messages).ToArray();
        Assert.Equal(3, stored.Length);
        Assert.All(stored, message => Assert.Equal(Encoding.ASCII.GetString(expected).TrimEnd('\r', '\n'), Encoding.ASCII.GetString(message.Content).TrimEnd('\r', '\n')));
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

    [Fact]
    public async Task MessageThatCannotBeSettledIsReportedAndNotUploadedAgain() {
        string file = Write("1.eml", "Subject: No id\r\n\r\nx\r\n");
        await using var server = new LoopbackImapMailbox();
        server.OnAppend = (_, _) => {
            // Other mail arrives at the same moment.
            server["INBOX"].Add(Encoding.ASCII.GetBytes("Subject: Other mail\r\n\r\nother\r\n"));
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
        Assert.Equal(2, (await UploadAsync(server, null, files)).ItemsUploaded);
        Assert.Equal(new[] { "1", "2", "3" }, server["INBOX"].Messages.Select(message => message.Subject));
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

        internal string GetLabels((string Id, byte[] Content, string[] Labels) message) =>
            string.Join(",", message.Labels.Select(id => _labels.Where(label => label.Id == id).Select(label => label.Name).FirstOrDefault() ?? id).OrderBy(name => name, StringComparer.Ordinal));

        internal async Task<MailboxUploadReport> UploadAsync(MailboxUploadOptions options) {
            using var client = new GmailApiClient(new HttpClient(this, disposeHandler: false), credential: new OAuthCredential { UserName = "joe", AccessToken = "test-only", ExpiresOn = DateTimeOffset.MaxValue });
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
                int start = int.Parse(System.Text.RegularExpressions.Regex.Match(request.RequestUri.Query, "startHistoryId=(\\d+)").Groups[1].Value) - 100;
                return Json(JsonSerializer.Serialize(new { history = Inserted.Skip(start).Select(message => new { messagesAdded = new[] { new { message = new { id = message.Id } } } }) }));
            }
            if (path.Contains("/messages/")) {
                string id = path.Substring(path.LastIndexOf('/') + 1);
                using var message = MimeKit.MimeMessage.Load(new MemoryStream(Inserted.Single(item => item.Id == id).Content));
                return Json(JsonSerializer.Serialize(new { id, payload = new { headers = new[] { new { name = "Message-Id", value = message.Headers["Message-ID"] } } } }));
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
