using System.Globalization;
using System.Text.RegularExpressions;
using PlaywrightSdk = Microsoft.Playwright;

namespace IntoChat.OS.Modules.Microsoft.Playwright;

public sealed record UiGeometryBox(float X, float Y, float Width, float Height)
{
    public float Right => X + Width;

    public float Bottom => Y + Height;

    public float HeightRatio(float viewportHeight) => viewportHeight > 0f ? Height / viewportHeight : 0f;

    public float WidthRatio(float viewportWidth) => viewportWidth > 0f ? Width / viewportWidth : 0f;

    public string Format(float viewportWidth = 1440f, float viewportHeight = 900f) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"x={X:0.#}, y={Y:0.#}, w={Width:0.#}, h={Height:0.#} ({WidthRatio(viewportWidth) * 100f:0.0}%w x {HeightRatio(viewportHeight) * 100f:0.0}%h)");
}

public static partial class UiNeuronPlaywrightExtensions
{
    private const float DefaultTimeoutMs = 15_000;
    private static readonly PlaywrightSdk.LocatorClickOptions ClickOpts = new() { Timeout = DefaultTimeoutMs, Force = true };

    private const string UnionBoxScript = """
        el => {
          const r = el.getBoundingClientRect();
          if (r.width > 1 && r.height > 1) return [r.x, r.y, r.width, r.height];
          let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
          for (const d of el.querySelectorAll('*')) {
            const dr = d.getBoundingClientRect();
            if (dr.width > 1 && dr.height > 1) {
              if (dr.left < minX) minX = dr.left;
              if (dr.top < minY) minY = dr.top;
              if (dr.right > maxX) maxX = dr.right;
              if (dr.bottom > maxY) maxY = dr.bottom;
            }
          }
          return (minX < maxX && minY < maxY) ? [minX, minY, maxX - minX, maxY - minY] : null;
        }
        """;

    private const string SubtreeTextScript = """
        el => {
          const items = [];
          const seen = new Set();
          const push = v => {
            v = (v || '').trim();
            if (v && !seen.has(v)) { seen.add(v); items.push(v); }
          };
          const walk = node => {
            if (node.nodeType === Node.ELEMENT_NODE) {
              push(node.getAttribute('aria-label'));
              if (node instanceof HTMLInputElement || node instanceof HTMLTextAreaElement) push(node.value);
            } else if (node.nodeType === Node.TEXT_NODE) {
              push(node.textContent);
            }
            for (const c of node.childNodes) walk(c);
          };
          walk(el);
          return items.join('\n');
        }
        """;

    [GeneratedRegex(@"\b\d{1,3}%", RegexOptions.CultureInvariant)]
    private static partial Regex ZoomPercentPattern();

    public static PlaywrightSdk.ILocator KeyedNode(this PlaywrightSdk.IPage page, string key)
    {
        ArgumentNullException.ThrowIfNull(page);
        return page.Locator($"[flt-semantics-identifier='key:{key}']");
    }

    public static PlaywrightSdk.ILocator ChildNode(this PlaywrightSdk.IPage page, string childPath)
    {
        ArgumentNullException.ThrowIfNull(page);
        return page.Locator($"[flt-semantics-identifier='child:{childPath}']");
    }

    public static PlaywrightSdk.ILocator SemanticsId(this PlaywrightSdk.IPage page, string identifier)
    {
        ArgumentNullException.ThrowIfNull(page);
        return page.Locator($"[flt-semantics-identifier='{identifier}']");
    }

    public static PlaywrightSdk.ILocator SemanticsPrefix(this PlaywrightSdk.IPage page, string prefix)
    {
        ArgumentNullException.ThrowIfNull(page);
        return page.Locator($"[flt-semantics-identifier^='{prefix}']");
    }

    public static async Task ClickButtonAsync(this PlaywrightSdk.IPage page, string key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        var scope = page.KeyedNode(key).First;
        await scope.WaitForAsync(new() { State = PlaywrightSdk.WaitForSelectorState.Visible, Timeout = DefaultTimeoutMs }).WaitAsync(ct).ConfigureAwait(false);
        var btn = scope.Locator("xpath=descendant-or-self::*[@role='button']").First;
        var target = await btn.CountAsync().WaitAsync(ct).ConfigureAwait(false) > 0 && await btn.IsVisibleAsync().WaitAsync(ct).ConfigureAwait(false) ? btn : scope;
        await ClickStableAsync(target, ct).ConfigureAwait(false);
    }

    public static PlaywrightSdk.ILocator ShellToggleInspector(this PlaywrightSdk.IPage page)
        => page.KeyedNode("shell-toggle-inspector");

    public static Task ToggleShellInspectorAsync(this PlaywrightSdk.IPage page, CancellationToken ct = default)
        => page.ClickButtonAsync("shell-toggle-inspector", ct);

    public static async Task<UiGeometryBox?> MeasureBoxAsync(this PlaywrightSdk.ILocator locator, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(locator);
        var first = locator.First;
        if (await first.CountAsync().WaitAsync(ct).ConfigureAwait(false) == 0) { return null; }
        var direct = await first.BoundingBoxAsync(new() { Timeout = DefaultTimeoutMs }).WaitAsync(ct).ConfigureAwait(false);
        if (direct is { Width: > 1f, Height: > 1f })
        {
            return new UiGeometryBox(direct.X, direct.Y, direct.Width, direct.Height);
        }
        var union = await first.EvaluateAsync<float[]?>(UnionBoxScript).WaitAsync(ct).ConfigureAwait(false);
        return union is { Length: 4 }
            ? new UiGeometryBox(union[0], union[1], union[2], union[3])
            : direct is not null ? new UiGeometryBox(direct.X, direct.Y, direct.Width, direct.Height) : null;
    }

    public static async Task<UiGeometryBox> WaitForBoxAsync(
        this PlaywrightSdk.ILocator locator,
        float minWidth = 1f,
        float minHeight = 1f,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(locator);
        await locator.First.WaitForAsync(new() { State = PlaywrightSdk.WaitForSelectorState.Attached, Timeout = DefaultTimeoutMs }).WaitAsync(ct).ConfigureAwait(false);
        UiGeometryBox? latest = null;
        for (var i = 0; i < 60; i++)
        {
            latest = await locator.MeasureBoxAsync(ct).ConfigureAwait(false);
            if (latest is { } b && b.Width >= minWidth && b.Height >= minHeight) { return b; }
            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, ct).ConfigureAwait(false);
        }
        return latest ?? new UiGeometryBox(0f, 0f, 0f, 0f);
    }

    public static Task<UiGeometryBox> MeasureKeyedBoxAsync(
        this PlaywrightSdk.IPage page,
        string key,
        float minWidth = 1f,
        float minHeight = 1f,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        return page.KeyedNode(key).WaitForBoxAsync(minWidth, minHeight, ct);
    }

    public static async Task<string> ReadSemanticsSubtreeTextAsync(this PlaywrightSdk.IPage page, string identifier, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        var host = page.SemanticsId(identifier).First;
        await host.WaitForAsync(new() { State = PlaywrightSdk.WaitForSelectorState.Attached, Timeout = DefaultTimeoutMs }).WaitAsync(ct).ConfigureAwait(false);
        return await host.EvaluateAsync<string>(SubtreeTextScript).WaitAsync(ct).ConfigureAwait(false);
    }

    public static async Task<string[]> ReadSemanticsIdentifiersAsync(this PlaywrightSdk.IPage page, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        return await page.EvaluateAsync<string[]>(
            "() => Array.from(document.querySelectorAll('[flt-semantics-identifier]')).map(e => e.getAttribute('flt-semantics-identifier') || '').filter(Boolean)")
            .WaitAsync(ct)
            .ConfigureAwait(false);
    }

    private static async Task ClickStableAsync(PlaywrightSdk.ILocator target, CancellationToken ct)
    {
        try
        {
            await target.ClickAsync(new() { Timeout = 4_000 }).WaitAsync(ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            await target.ClickAsync(ClickOpts).WaitAsync(ct).ConfigureAwait(false);
        }
        catch (PlaywrightSdk.PlaywrightException)
        {
            await target.ClickAsync(ClickOpts).WaitAsync(ct).ConfigureAwait(false);
        }
    }
}
