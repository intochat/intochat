using PlaywrightSdk = Microsoft.Playwright;

namespace IntoChat.OS.Modules.Microsoft.Playwright;

public static partial class UiNeuronPlaywrightExtensions
{
    private const string ZoomFallbackScript = """
        () => {
          const host = document.querySelector('flt-semantics-host');
          if (!host) return '';
          const text = host.innerText || '';
          const m = text.match(/\b\d{1,3}%/);
          return m ? m[0] : '';
        }
        """;

    public static PlaywrightSdk.ILocator SceneCanvas(this PlaywrightSdk.IPage page, string sceneKey = "brain")
        => page.SemanticsId($"scene:{sceneKey}");

    public static PlaywrightSdk.ILocator SceneCameraHud(this PlaywrightSdk.IPage page)
        => page.KeyedNode("flame-camera-hud");

    public static PlaywrightSdk.ILocator SceneFollowLive(this PlaywrightSdk.IPage page)
        => page.KeyedNode("flame-follow-live");

    public static PlaywrightSdk.ILocator SceneViewportMinimap(this PlaywrightSdk.IPage page)
        => page.KeyedNode("flame-viewport-minimap");

    public static Task ToggleSceneFollowLiveAsync(this PlaywrightSdk.IPage page, CancellationToken ct = default) =>
        ClickSceneHudAsync(page, ["key:flame-follow-live", "flame-follow-live"], ["Follow live", "Follow Live", "Live"], ct);

    public static async Task ClickSceneMinimapAsync(
        this PlaywrightSdk.IPage page,
        float normalizedX = 0.5f,
        float normalizedY = 0.5f,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        var minimap = page.SceneViewportMinimap().First;
        var box = await minimap.WaitForBoxAsync(8f, 8f, ct).ConfigureAwait(false);
        if (box.Width > 1f && box.Height > 1f)
        {
            var clampedX = Math.Clamp(normalizedX, 0.05f, 0.95f);
            var clampedY = Math.Clamp(normalizedY, 0.05f, 0.95f);
            await page.Mouse.ClickAsync(box.X + (box.Width * clampedX), box.Y + (box.Height * clampedY)).WaitAsync(ct).ConfigureAwait(false);
            return;
        }
        await minimap.ClickAsync(ClickOpts).WaitAsync(ct).ConfigureAwait(false);
    }

    public static async Task<UiGeometryBox> MeasureSceneCanvasBoxAsync(
        this PlaywrightSdk.IPage page,
        string sceneKey = "brain",
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        var named = page.SceneCanvas(sceneKey);
        if (await named.CountAsync().WaitAsync(ct).ConfigureAwait(false) > 0)
        {
            return await named.WaitForBoxAsync(100f, 100f, ct).ConfigureAwait(false);
        }
        return await page.SemanticsPrefix("scene:").WaitForBoxAsync(100f, 100f, ct).ConfigureAwait(false);
    }

    public static Task ZoomSceneInAsync(this PlaywrightSdk.IPage page, CancellationToken ct = default) =>
        ClickSceneHudAsync(page, ["key:flame-zoom-in", "flame-zoom-in", "scene-camera-zoom-in", "camera-zoom-in", "key:camera-zoom-in"], ["Zoom in", "+"], ct);

    public static Task ZoomSceneOutAsync(this PlaywrightSdk.IPage page, CancellationToken ct = default) =>
        ClickSceneHudAsync(page, ["key:flame-zoom-out", "flame-zoom-out", "scene-camera-zoom-out", "camera-zoom-out", "key:camera-zoom-out"], ["Zoom out", "-", "−"], ct);

    public static Task FitSceneCameraAsync(this PlaywrightSdk.IPage page, CancellationToken ct = default) =>
        ClickSceneHudAsync(page, ["key:flame-fit", "flame-fit", "scene-camera-fit", "camera-fit", "key:camera-fit"], ["Fit to graph", "Fit"], ct);

    public static Task ResetSceneCameraAsync(this PlaywrightSdk.IPage page, CancellationToken ct = default) =>
        ClickSceneHudAsync(page, ["key:flame-reset", "flame-reset", "scene-camera-reset", "camera-reset", "key:camera-reset"], ["Reset camera", "Reset"], ct);

    public static async Task<string> ReadSceneZoomTextAsync(this PlaywrightSdk.IPage page, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        foreach (var id in new[] { "key:flame-zoom-readout", "flame-zoom-readout", "key:flame-camera-hud", "scene-camera-zoom", "camera-zoom" })
        {
            var loc = page.SemanticsId(id).First;
            if (await loc.CountAsync().WaitAsync(ct).ConfigureAwait(false) == 0) { continue; }
            var aria = await loc.GetAttributeAsync("aria-label", new() { Timeout = DefaultTimeoutMs }).WaitAsync(ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(aria))
            {
                var ariaMatch = ZoomPercentPattern().Match(aria);
                return ariaMatch.Success ? ariaMatch.Value : aria.Trim();
            }
            var txt = (await loc.InnerTextAsync(new() { Timeout = DefaultTimeoutMs }).WaitAsync(ct).ConfigureAwait(false)).Trim();
            if (txt.Length > 0)
            {
                var txtMatch = ZoomPercentPattern().Match(txt);
                return txtMatch.Success ? txtMatch.Value : txt;
            }
        }
        return await page.EvaluateAsync<string>(ZoomFallbackScript).WaitAsync(ct).ConfigureAwait(false);
    }

    public static async Task PanSceneByDragAsync(this PlaywrightSdk.IPage page, float deltaX, float deltaY, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        var size = page.ViewportSize;
        var startX = (size?.Width ?? 1600) * 0.5f;
        var startY = (size?.Height ?? 1000) * 0.5f;
        await page.Mouse.MoveAsync(startX, startY).WaitAsync(ct).ConfigureAwait(false);
        await page.Mouse.DownAsync().WaitAsync(ct).ConfigureAwait(false);
        await page.Mouse.MoveAsync(startX + deltaX, startY + deltaY, new() { Steps = 6 }).WaitAsync(ct).ConfigureAwait(false);
        await page.Mouse.UpAsync().WaitAsync(ct).ConfigureAwait(false);
    }

    public static Task StepTimeTravelBackwardAsync(this PlaywrightSdk.IPage page, CancellationToken ct = default) => PressKeyAsync(page, "ArrowLeft", ct);
    public static Task StepTimeTravelForwardAsync(this PlaywrightSdk.IPage page, CancellationToken ct = default) => PressKeyAsync(page, "ArrowRight", ct);
    public static Task ToggleTimeTravelModeAsync(this PlaywrightSdk.IPage page, CancellationToken ct = default) => PressKeyAsync(page, "Space", ct);
    public static Task JumpTimeTravelFirstAsync(this PlaywrightSdk.IPage page, CancellationToken ct = default) => PressKeyAsync(page, "Home", ct);
    public static Task JumpTimeTravelLastAsync(this PlaywrightSdk.IPage page, CancellationToken ct = default) => PressKeyAsync(page, "End", ct);

    private static Task PressKeyAsync(PlaywrightSdk.IPage page, string key, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(page);
        return page.Keyboard.PressAsync(key).WaitAsync(ct);
    }

    private static async Task ClickSceneHudAsync(PlaywrightSdk.IPage page, string[] candidateIds, string[] candidateLabels, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(page);
        var target = await ResolveSceneHudButtonAsync(page, candidateIds, candidateLabels, ct).ConfigureAwait(false);
        await target.ClickAsync(ClickOpts).WaitAsync(ct).ConfigureAwait(false);
    }

    private static async Task<PlaywrightSdk.ILocator> ResolveSceneHudButtonAsync(
        PlaywrightSdk.IPage page,
        string[] candidateIds,
        string[] candidateLabels,
        CancellationToken ct)
    {
        foreach (var id in candidateIds)
        {
            var scope = page.SemanticsId(id).First;
            if (await scope.CountAsync().WaitAsync(ct).ConfigureAwait(false) > 0)
            {
                var innerBtn = scope.Locator("xpath=descendant-or-self::*[@role='button']").First;
                return await innerBtn.CountAsync().WaitAsync(ct).ConfigureAwait(false) > 0 ? innerBtn : scope;
            }
        }
        foreach (var label in candidateLabels)
        {
            var byRole = page.GetByRole(PlaywrightSdk.AriaRole.Button, new() { Name = label, Exact = true }).First;
            if (await byRole.CountAsync().WaitAsync(ct).ConfigureAwait(false) > 0) { return byRole; }
        }
        return page.GetByText(candidateLabels[^1], new() { Exact = true }).First;
    }
}
