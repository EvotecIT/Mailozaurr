using System;
using System.IO;
using System.Linq;
using OfficeIMO;
using OfficeIMO.Email;
using Xunit;

namespace Mailozaurr.Tests;

public class EmailMessageConversionTests {
    [Fact]
    public void ConvertEmlToMsg_CreatesOutputDirectory() {
        var emlDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(emlDir);
        var emlPath = Path.Combine(emlDir, "sample.eml");
        File.WriteAllText(emlPath, "From: a@example.com\r\nTo: a@example.com\r\nSubject: Test\r\nDate: Mon, 21 Jun 2021 10:00:00 +0000\r\nMIME-Version: 1.0\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nHello");

        var outputDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var results = EmailMessage.ConvertEmlToMsg(new[] { emlPath }, outputDir, true).ToList();
        Assert.True(results[0].Status);
        Assert.True(Directory.Exists(outputDir));
        Assert.True(File.Exists(Path.Combine(outputDir, "sample.msg")));

        Directory.Delete(emlDir, true);
        Directory.Delete(outputDir, true);
    }

    [Fact]
    public void ConvertEmlToMsg_MultipleFiles() {
        var tmpDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(tmpDir);

        var eml1 = Path.Combine(tmpDir, "a.eml");
        File.WriteAllText(eml1, "From: a@example.com\r\nTo: a@example.com\r\nSubject: A\r\nDate: Mon, 21 Jun 2021 10:00:00 +0000\r\nMIME-Version: 1.0\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nHello");
        var eml2 = Path.Combine(tmpDir, "b.eml");
        File.WriteAllText(eml2, "From: b@example.com\r\nTo: b@example.com\r\nSubject: B\r\nDate: Mon, 21 Jun 2021 10:00:00 +0000\r\nMIME-Version: 1.0\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nWorld");

        var outputDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var results = EmailMessage.ConvertEmlToMsg(new[] { eml1, eml2 }, outputDir, true).ToList();

        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.True(r.Status));
        Assert.True(File.Exists(Path.Combine(outputDir, "a.msg")));
        Assert.True(File.Exists(Path.Combine(outputDir, "b.msg")));

        Directory.Delete(tmpDir, true);
        Directory.Delete(outputDir, true);
    }

    [Fact]
    public void ConvertMsgToEml_CreatesOutputDirectory() {
        var tmpDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(tmpDir);
        var emlPath = Path.Combine(tmpDir, "sample.eml");
        File.WriteAllText(emlPath, "From: a@example.com\r\nTo: a@example.com\r\nSubject: Test\r\nDate: Mon, 21 Jun 2021 10:00:00 +0000\r\nMIME-Version: 1.0\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nHello");

        var msgDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(msgDir);
        var msgPath = Path.Combine(msgDir, "sample.msg");
        using (var replied = EmailDocument.Load(emlPath)) {
            replied.MessageMetadata.IconIndex = 0x105;
            replied.Save(msgPath);
        }

        var outputDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var strict = EmailMessage.ConvertMsgToEml(new[] { msgPath }, outputDir, true).ToList();
        Assert.Single(strict);
        Assert.False(strict[0].Status);
        Assert.Contains("EMAIL_SOURCE_METADATA_NOT_REPRESENTED_IN_EML", strict[0].Error, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(outputDir, "sample.eml")));

        var results = EmailMessage.ConvertMsgToEml(new[] { msgPath }, outputDir, true,
            new EmailSaveOptions { LossPolicy = OfficeLossPolicy.Report }).ToList();

        Assert.Single(results);
        Assert.True(results[0].Status);
        Assert.Contains(results[0].Warnings, warning => warning.StartsWith("EMAIL_SOURCE_METADATA_NOT_REPRESENTED_IN_EML", StringComparison.Ordinal));
        Assert.True(Directory.Exists(outputDir));
        Assert.True(File.Exists(Path.Combine(outputDir, "sample.eml")));


        Directory.Delete(tmpDir, true);
        Directory.Delete(msgDir, true);
        Directory.Delete(outputDir, true);
    }

    [Fact]
    public void ConvertEmlToMsg_DoesNotOverwriteWhenForceFalse() {
        var tmpDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var outputDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(tmpDir);
        Directory.CreateDirectory(outputDir);
        try {
            var emlPath = Path.Combine(tmpDir, "sample.eml");
            File.WriteAllText(emlPath, "From: a@example.com\r\nTo: a@example.com\r\nSubject: Test\r\nDate: Mon, 21 Jun 2021 10:00:00 +0000\r\nMIME-Version: 1.0\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nHello");
            var msgPath = Path.Combine(outputDir, "sample.msg");
            File.WriteAllText(msgPath, "sentinel");

            var result = EmailMessage.ConvertEmlToMsg(new FileInfo(emlPath), new FileInfo(msgPath), false);

            Assert.False(result.Status);
            Assert.NotNull(result.Error);
            Assert.Contains("already exists", result.Error!, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("sentinel", File.ReadAllText(msgPath));
        } finally {
            Directory.Delete(tmpDir, true);
            Directory.Delete(outputDir, true);
        }
    }

    [Fact]
    public void ConvertEmlToMsg_OverwritesWhenForceTrue() {
        var tmpDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var outputDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(tmpDir);
        Directory.CreateDirectory(outputDir);
        try {
            var emlPath = Path.Combine(tmpDir, "sample.eml");
            File.WriteAllText(emlPath, "From: a@example.com\r\nTo: a@example.com\r\nSubject: Test\r\nDate: Mon, 21 Jun 2021 10:00:00 +0000\r\nMIME-Version: 1.0\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nHello");
            var msgPath = Path.Combine(outputDir, "sample.msg");
            File.WriteAllText(msgPath, "sentinel");
            var sentinelLength = new FileInfo(msgPath).Length;

            var result = EmailMessage.ConvertEmlToMsg(new FileInfo(emlPath), new FileInfo(msgPath), true);

            Assert.True(result.Status);
            Assert.True(File.Exists(msgPath));
            Assert.True(new FileInfo(msgPath).Length > sentinelLength);
        } finally {
            Directory.Delete(tmpDir, true);
            Directory.Delete(outputDir, true);
        }
    }

    [Fact]
    public async Task ConvertEmlToMsg_RejectsReadDiagnosticsBeforeWritingOutput() {
        var tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(tempDir);
        try {
            string emlPath = Path.Combine(tempDir, "invalid.eml");
            string syncMsgPath = Path.Combine(tempDir, "sync.msg");
            string asyncMsgPath = Path.Combine(tempDir, "async.msg");
            File.WriteAllText(emlPath,
                "From: a@example.com\r\nTo: b@example.com\r\nSubject: Invalid\r\n" +
                "MIME-Version: 1.0\r\nContent-Type: text/plain; charset=utf-8\r\n" +
                "Content-Transfer-Encoding: base64\r\n\r\n!!!!");
            Assert.True(MailFileReader.Read(emlPath).HasErrors);

            EmlConversionResult syncResult = EmailMessage.ConvertEmlToMsg(
                new FileInfo(emlPath), new FileInfo(syncMsgPath), true);
            EmlConversionResult asyncResult = await EmailMessage.ConvertEmlToMsgAsync(
                new FileInfo(emlPath), new FileInfo(asyncMsgPath), true);

            Assert.False(syncResult.Status);
            Assert.Contains("EMAIL_MIME_BASE64_INVALID", syncResult.Error, StringComparison.Ordinal);
            Assert.False(File.Exists(syncMsgPath));
            Assert.False(asyncResult.Status);
            Assert.Contains("EMAIL_MIME_BASE64_INVALID", asyncResult.Error, StringComparison.Ordinal);
            Assert.False(File.Exists(asyncMsgPath));
        } finally {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task ConvertEmlToMsg_RejectsWriterDiagnosticsBeforeFinalizingOutput() {
        var tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(tempDir);
        try {
            string emlPath = Path.Combine(tempDir, "invalid-rtf.eml");
            string syncMsgPath = Path.Combine(tempDir, "sync.msg");
            string asyncMsgPath = Path.Combine(tempDir, "async.msg");
            File.WriteAllText(emlPath,
                "From: a@example.com\r\nTo: b@example.com\r\nSubject: Invalid RTF\r\n" +
                "MIME-Version: 1.0\r\nContent-Type: text/rtf; charset=utf-8\r\n" +
                "Content-Transfer-Encoding: 8bit\r\n\r\n{\\rtf1 Emoji: \ud83d\ude42}",
                System.Text.Encoding.UTF8);
            Assert.False(MailFileReader.Read(emlPath).HasErrors);

            EmlConversionResult syncResult = EmailMessage.ConvertEmlToMsg(
                new FileInfo(emlPath), new FileInfo(syncMsgPath), true);
            EmlConversionResult asyncResult = await EmailMessage.ConvertEmlToMsgAsync(
                new FileInfo(emlPath), new FileInfo(asyncMsgPath), true);

            Assert.False(syncResult.Status);
            Assert.Contains("EMAIL_MSG_RTF_CHARACTER_UNENCODABLE", syncResult.Error, StringComparison.Ordinal);
            Assert.False(File.Exists(syncMsgPath));
            Assert.False(asyncResult.Status);
            Assert.Contains("EMAIL_MSG_RTF_CHARACTER_UNENCODABLE", asyncResult.Error, StringComparison.Ordinal);
            Assert.False(File.Exists(asyncMsgPath));
        } finally {
            Directory.Delete(tempDir, true);
        }
    }
}
