using System.Text;
using MimeKit;

namespace IntoChat.OS.Modules.Google.Gmail.Tests.Unit;

public sealed class GmailPayloadFacts
{
    private static readonly byte[] Key = Enumerable.Range(0, 32).Select(value => (byte)value).ToArray();

    [Fact]
    public async Task PageTokenBindingBoundsAndMimeDraftEncoding()
    {
        AContinuationIsAuthenticatedAndBoundToItsMailboxGrant();
        foreach (var length in new[] { 4096, 4097, 5900 })
        {
            var provider = new string('x', length);
            var token = GmailPageTokens.Write(provider, "brain/gmail/primary", "fixture@example.test", 7, Key);
            Assert.True(GmailPageTokens.TryRead(token, "brain/gmail/primary", "fixture@example.test", 7, Key, out var actual));
            Assert.Equal(provider, actual);
        }
        Assert.Throws<InvalidDataException>(() => GmailPageTokens.Write(new string('x', 8192), "brain/gmail/primary", "fixture@example.test", 7, Key));
        foreach (var bad in new[] { "", "not-a-provider-token", "a.b.c", "%%.%%" })
        {
            Assert.False(GmailPageTokens.TryRead(bad, "brain/gmail/primary", "fixture@example.test", 1, Key, out _));
        }
        await MimeEncodingRoundTripsHeadersRecipientsAndUnicodeBody();
        await AnEmptySubjectAndBodyRemainValidMime();
    }

    private static void AContinuationIsAuthenticatedAndBoundToItsMailboxGrant()
    {
        var token = GmailPageTokens.Write("opaque+/provider==", "brain/gmail/primary", "fixture@example.test", 7, Key);
        Assert.True(GmailPageTokens.TryRead(token, "brain/gmail/primary", "fixture@example.test", 7, Key, out var provider));
        Assert.Equal("opaque+/provider==", provider);
        Assert.False(GmailPageTokens.TryRead(token, "another/gmail/primary", "fixture@example.test", 7, Key, out _));
        Assert.False(GmailPageTokens.TryRead(token, "brain/gmail/primary", "other@example.test", 7, Key, out _));
        Assert.False(GmailPageTokens.TryRead(token, "brain/gmail/primary", "fixture@example.test", 8, Key, out _));
        Assert.False(GmailPageTokens.TryRead(token, "brain/gmail/primary", "fixture@example.test", 7, new byte[32], out _));
        var parts = token.Split('.');
        parts[0] = (parts[0][0] == 'A' ? "B" : "A") + parts[0][1..];
        Assert.False(GmailPageTokens.TryRead(string.Join('.', parts), "brain/gmail/primary", "fixture@example.test", 7, Key, out _));
    }

    private static async Task MimeEncodingRoundTripsHeadersRecipientsAndUnicodeBody()
    {
        var bytes = await GmailDraftPayload.EncodeAsync(["Example Person <to@example.test>"], ["cc@example.test"], ["hidden@example.test"],
            "Résumé ✓", "Hello, κόσμε!\nSecond line.", TestContext.Current.CancellationToken);
        using var stream = new MemoryStream(bytes);
        using var mime = await MimeMessage.LoadAsync(stream, MimeContentStorage.Memory, TestContext.Current.CancellationToken);
        Assert.Equal("Résumé ✓", mime.Subject);
        Assert.Equal("to@example.test", Assert.Single(mime.To.Mailboxes).Address);
        Assert.Equal("cc@example.test", Assert.Single(mime.Cc.Mailboxes).Address);
        Assert.Equal("hidden@example.test", Assert.Single(mime.Bcc.Mailboxes).Address);
        Assert.NotNull(mime.TextBody);
        Assert.Equal("Hello, κόσμε!\nSecond line.", mime.TextBody.Replace("\r\n", "\n", StringComparison.Ordinal));
        Assert.Empty(mime.Attachments);
        Assert.DoesNotContain("Résumé", Encoding.ASCII.GetString(bytes), StringComparison.Ordinal);
    }

    private static async Task AnEmptySubjectAndBodyRemainValidMime()
    {
        var bytes = await GmailDraftPayload.EncodeAsync(["to@example.test"], [], [], "", "", TestContext.Current.CancellationToken);
        using var stream = new MemoryStream(bytes);
        using var mime = await MimeMessage.LoadAsync(stream, MimeContentStorage.Memory, TestContext.Current.CancellationToken);
        Assert.Equal("", mime.Subject);
        Assert.Equal("", mime.TextBody);
    }
}
