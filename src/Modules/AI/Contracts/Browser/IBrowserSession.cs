namespace IntoChat.OS.Modules.AI.Browser;

public sealed record BrowserAccessibilityNode(
    string Role,
    string Name,
    string? Selector = null,
    double? Nx = null,
    double? Ny = null,
    IReadOnlyList<BrowserAccessibilityNode>? Children = null);

public sealed record BrowserViewportFrame(
    byte[] ImageBytes,
    string ContentType,
    int Width,
    int Height,
    string Url,
    DateTimeOffset CapturedAtUtc);

public sealed record BrowserActionResult(
    bool Succeeded,
    string Url,
    string? Error = null);

public interface IBrowserSession : IAsyncDisposable
{
    string SessionId { get; }
    string CurrentUrl { get; }

    Task<BrowserActionResult> OpenAsync(string url, CancellationToken cancellationToken = default);
    Task<BrowserActionResult> ClickAsync(double nx, double ny, CancellationToken cancellationToken = default);
    Task<BrowserActionResult> ClickSelectorAsync(string selector, CancellationToken cancellationToken = default);
    Task<BrowserActionResult> TypeAsync(string text, bool pressEnter = false, CancellationToken cancellationToken = default);
    Task<BrowserAccessibilityNode> SnapshotAccessibilityTreeAsync(CancellationToken cancellationToken = default);
    Task<BrowserViewportFrame> CaptureFrameAsync(CancellationToken cancellationToken = default);
}
