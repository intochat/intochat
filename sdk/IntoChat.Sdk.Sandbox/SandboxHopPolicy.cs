namespace IntoChat.Sdk.Sandbox;

/// <summary>
/// Fail-closed loop circuit breaker for recursive sandbox script dispatches and signal emissions.
/// </summary>
public static class SandboxHopPolicy
{
    public const int MaxHopCount = 16;

    public static bool TryAdvanceHop(int currentHop, out int nextHop, out string? error)
    {
        if (currentHop < 0)
        {
            nextHop = currentHop;
            error = $"Invalid sandbox hop count {currentHop}: hop count must be non-negative.";
            return false;
        }

        if (currentHop >= MaxHopCount)
        {
            nextHop = currentHop;
            error = $"Sandbox loop circuit breaker tripped: hop count {currentHop} reached limit {MaxHopCount}.";
            return false;
        }

        nextHop = currentHop + 1;
        error = null;
        return true;
    }
}
