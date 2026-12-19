using DigitalBrain.Modules.Options;

namespace IntoChat.OS.Modules.Apps;

public sealed class AppsOptions : IModuleOptions
{
    public string? FastPathModel { get; set; }
    public string? FastPathReasoning { get; set; } = "none";
    public int FastPathMaxOutputTokens { get; set; } = 2000;
    public int BuildFreshForSeconds { get; set; } = 900;

    public void Validate()
    {
        if (BuildFreshForSeconds < 0) { throw new InvalidOperationException("BuildFreshForSeconds cannot be negative."); }
        if (FastPathReasoning is { Length: > 0 } reasoning && reasoning.ToLowerInvariant() is not ("none" or "low" or "medium" or "high" or "xhigh"))
        {
            throw new InvalidOperationException("FastPathReasoning must be none, low, medium, high or xhigh.");
        }
        if (FastPathMaxOutputTokens <= 0) { throw new InvalidOperationException("FastPathMaxOutputTokens must be positive."); }
    }
}
