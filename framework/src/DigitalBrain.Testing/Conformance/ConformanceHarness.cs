using Xunit;

namespace DigitalBrain.Testing.Conformance;

public abstract class ConformanceHarness<TSubject> where TSubject : class
{
    protected const int Timeout = 30_000;

    protected abstract Task<TSubject> ConnectSubject(CancellationToken ct);

    protected virtual void ValidateSubject(TSubject subject)
    {
    }

    protected async Task<(TSubject Subject, CancellationToken Ct)> Open()
    {
        var ct = TestContext.Current.CancellationToken;
        var subject = await ConnectSubject(ct).ConfigureAwait(false);
        Assert.NotNull(subject);
        ValidateSubject(subject);
        return (subject, ct);
    }

    protected static string Unique(string prefix) => $"kit-{prefix}-{Guid.NewGuid():N}";
}
