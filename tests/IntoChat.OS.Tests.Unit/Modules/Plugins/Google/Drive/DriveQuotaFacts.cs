using System.Net;
using DigitalBrain.Capabilities.Storage;

namespace IntoChat.OS.Modules.Google.Drive.Tests.Unit;

public sealed class DriveQuotaFacts
{
    [Fact]
    public void DriveQuota_ParsesKnownUnlimitedOverQuotaAndMalformedInputs()
    {
        var known = DriveQuota.From("""{"storageQuota":{"limit":"100","usage":"40"}}""");
        Assert.Equal((QuotaState.Known, 40L, 100L, true), (known.State, known.Used, known.Total, known.Pooled));

        var unlimited = DriveQuota.From("""{"storageQuota":{"usage":"40"}}""");
        Assert.Equal((QuotaState.Unlimited, 40L, true), (unlimited.State, unlimited.Used, unlimited.Pooled));
        Assert.Null(unlimited.Total);

        var over = DriveQuota.From("""{"storageQuota":{"limit":"100","usage":"140"}}""");
        Assert.Equal((100L, 100L), (over.Used!.Value, over.Total!.Value));

        foreach (var json in new[]
        {
            """{"user":{"emailAddress":"a@b.c"}}""",
            """{"storageQuota":{"limit":"lots","usage":"40"}}""",
            """{"storageQuota":{"limit":"100"}}""",
            "not json",
        })
        {
            var unknown = DriveQuota.From(json);
            Assert.Equal(QuotaState.Unknown, unknown.State);
            Assert.Null(unknown.Used);
            Assert.Null(unknown.Total);
        }
    }

    [Fact]
    public void DriveErrors_MapsStatusAndReasonWithoutLeakingSecrets()
    {
        (int Status, string? Reason, string Code)[] cases =
        [
            (404, null, "not-found"),
            (401, null, "needs-auth"),
            (403, "storageQuotaExceeded", "quota-exceeded"),
            (403, "insufficientFilePermissions", "denied"),
            (403, "insufficientPermissions", "unsupported"),
            (403, "rateLimitExceeded", "unavailable"),
            (429, null, "unavailable"),
            (503, null, "unavailable"),
        ];
        foreach (var (status, reason, code) in cases)
        {
            Assert.Equal(code, DriveErrors.Map((HttpStatusCode)status, reason, new ItemId("file")).Code);
        }

        Assert.Equal("storageQuotaExceeded", DriveErrors.ReasonOf("""{"error":{"code":403,"errors":[{"reason":"storageQuotaExceeded"}],"message":"Bearer secret"}}"""));
        Assert.Null(DriveErrors.ReasonOf("<html>"));
        Assert.DoesNotContain("secret", DriveErrors.Map(HttpStatusCode.Forbidden, "storageQuotaExceeded", new ItemId("file")).Message, StringComparison.Ordinal);
    }
}
