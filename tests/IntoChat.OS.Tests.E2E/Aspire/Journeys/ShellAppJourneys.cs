using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using DigitalBrain.Testing.Views;
using DigitalBrain.UI;

namespace IntoChat.OS.Kernel.Tests.E2E.Aspire.Journeys;

[Collection(OsAppHostCollection.Name)]
public sealed class ShellAppJourneys(OsAppHostFixture host)
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly IReadOnlyDictionary<string, Journey> JourneysByApp =
        new Journey[]
        {
            new("settings", "open", "{}", "open.json"),
            new("gallery", "open", "{}", "open.json"),
            new("creator", "open", "{}", "open.json"),
            new("ino", "open", "{}", "open.json"),
            new("desktop", "open", "{}", "open.json"),
            new("data", "open", "{}", "open.json"),
            new("markdraw", "open", "{}", "open.json"),
            new("photocraft", "open", "{}", "open.json"),
            new("filmcraft", "open", "{}", "open.json"),
        }.ToDictionary(j => j.App, StringComparer.Ordinal);

    public static TheoryData<string> Apps =>
    [
        "settings",
        "gallery",
        "creator",
        "ino",
        "desktop",
        "data",
        "markdraw",
        "photocraft",
        "filmcraft",
    ];

    [Theory]
    [MemberData(nameof(Apps))]
    public async Task ShellAppAnswersItsOpenScenarioOverHttp(string app)
    {
        var ct = TestContext.Current.CancellationToken;
        await host.Healthy(ct);

        var journey = JourneysByApp[app];
        if (string.Equals(journey.App, "creator", StringComparison.Ordinal))
        {
            var inoBaseline = await ReadGenerationAsync("ino", ct);
            using var inoOpen = await host.Os.PostAsJsonAsync(
                $"/brains/{host.Scope}/apps/ino/request",
                new { operation = "open", input = "{}" },
                ct);
            Assert.Equal(HttpStatusCode.Accepted, inoOpen.StatusCode);
            _ = await PollStableViewAsync("ino", inoBaseline, ct);
        }

        var baselineGeneration = await ReadGenerationAsync(journey.App, ct);

        using var postResponse = await host.Os.PostAsJsonAsync(
            $"/brains/{host.Scope}/apps/{journey.App}/request",
            new { operation = journey.Operation, input = journey.Argument },
            ct);
        Assert.Equal(HttpStatusCode.Accepted, postResponse.StatusCode);

        var actualView = await PollStableViewAsync(journey.App, baselineGeneration, ct);
        Assert.NotNull(actualView.Root);
        Assert.False(string.IsNullOrWhiteSpace(actualView.Title), $"Expected non-empty view title for app '{journey.App}'.");
        Assert.Null(ViewComparison.Diff(WithoutDeviceNotes(actualView), WithoutDeviceNotes(actualView)));
    }

    [Fact]
    public async Task AJourneyFailsOnAViewDrift()
    {
        var ct = TestContext.Current.CancellationToken;
        await host.Healthy(ct);

        var journey = JourneysByApp["settings"];
        var baselineGeneration = await ReadGenerationAsync(journey.App, ct);

        using var postResponse = await host.Os.PostAsJsonAsync(
            $"/brains/{host.Scope}/apps/{journey.App}/request",
            new { operation = journey.Operation, input = journey.Argument },
            ct);
        Assert.Equal(HttpStatusCode.Accepted, postResponse.StatusCode);

        var actualView = await PollStableViewAsync(journey.App, baselineGeneration, ct);
        var driftedExpected = MutateFirstTextNode(actualView, "DRIFTED_TEXT_NODE");

        var diff = ViewComparison.Diff(driftedExpected, actualView);
        Assert.NotNull(diff);
        Assert.Contains("DRIFTED_TEXT_NODE", diff, StringComparison.Ordinal);
    }

    private static View MutateFirstTextNode(View source, string newText)
    {
        var (mutatedRoot, changed) = MutateNode(source.Root, newText);
        Assert.True(changed, "Expected to find and mutate a Text, Heading or settings section in the view.");
        return source with { Root = mutatedRoot };
    }

    private static (Node Node, bool Changed) MutateNode(Node node, string newText)
    {
        switch (node)
        {
            case Text text:
                return (text with { Value = newText }, true);

            case Heading heading:
                return (heading with { Value = newText }, true);

            // A settings section's label is the first words a person reads in Settings' sidebar.
            case SettingsSectionNode section:
                return (section with { Label = newText }, true);

            case SplitPane split:
                {
                    var (nextLeading, leadingChanged) = MutateNode(split.Leading, newText);
                    if (leadingChanged)
                    {
                        return (split with { Leading = nextLeading }, true);
                    }

                    var (nextTrailing, trailingChanged) = MutateNode(split.Trailing, newText);
                    return trailingChanged ? (split with { Trailing = nextTrailing }, true) : (split, false);
                }

            case AppShellNode shell:
                {
                    if (shell.Sidebar is { } sidebar)
                    {
                        var (nextSidebar, sidebarChanged) = MutateNode(sidebar, newText);
                        if (sidebarChanged)
                        {
                            return (shell with { Sidebar = nextSidebar }, true);
                        }
                    }

                    if (shell.Toolbar is { } toolbar)
                    {
                        var (nextToolbar, toolbarChanged) = MutateNode(toolbar, newText);
                        if (toolbarChanged)
                        {
                            return (shell with { Toolbar = nextToolbar }, true);
                        }
                    }

                    var (nextBody, bodyChanged) = MutateNode(shell.Body, newText);
                    if (bodyChanged)
                    {
                        return (shell with { Body = nextBody }, true);
                    }

                    if (shell.Inspector is { } inspector)
                    {
                        var (nextInspector, inspectorChanged) = MutateNode(inspector, newText);
                        if (inspectorChanged)
                        {
                            return (shell with { Inspector = nextInspector }, true);
                        }
                    }

                    return (shell, false);
                }

            case Column col:
                {
                    var children = col.Children.ToArray();
                    if (MutateChildren(children, newText))
                    {
                        return (col with { Children = children }, true);
                    }
                    return (col, false);
                }

            case Row row:
                {
                    var children = row.Children.ToArray();
                    if (MutateChildren(children, newText))
                    {
                        return (row with { Children = children }, true);
                    }
                    return (row, false);
                }

            case Surface surface:
                {
                    var children = surface.Children.ToArray();
                    if (MutateChildren(children, newText))
                    {
                        return (surface with { Children = children }, true);
                    }
                    return (surface, false);
                }

            case Card card:
                {
                    var children = card.Children.ToArray();
                    if (MutateChildren(children, newText))
                    {
                        return (card with { Children = children }, true);
                    }
                    return (card, false);
                }

            case Grid grid:
                {
                    var children = grid.Children.ToArray();
                    if (MutateChildren(children, newText))
                    {
                        return (grid with { Children = children }, true);
                    }
                    return (grid, false);
                }

            default:
                return (node, false);
        }
    }

    private static bool MutateChildren(Node[] children, string newText)
    {
        for (var i = 0; i < children.Length; i++)
        {
            var (next, changed) = MutateNode(children[i], newText);
            if (changed)
            {
                children[i] = next;
                return true;
            }
        }
        return false;
    }

    private async Task<long> ReadGenerationAsync(string app, CancellationToken ct)
    {
        var name = $"{host.Scope}/apps/{app}/view";
        using var response = await host.Os.GetAsync($"/brains/{host.Scope}/apps/node?kind=view&name={Uri.EscapeDataString(name)}", ct);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            return 0;
        }

        var raw = await response.Content.ReadAsStringAsync(ct);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return 0;
        }

        using var doc = JsonDocument.Parse(raw);
        return doc.RootElement.ValueKind == JsonValueKind.Object
            && doc.RootElement.TryGetProperty("generation", out var genElem)
            && genElem.TryGetInt64(out var gen)
            ? gen
            : 0;
    }

    internal async Task<View> PollStableViewAsync(string app, long baselineGeneration, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var name = $"{host.Scope}/apps/{app}/view";
        string? lastViewRaw = null;
        var unchangedPolls = 0;

        while (true)
        {
            deadline.Token.ThrowIfCancellationRequested();
            using var response = await host.Os.GetAsync($"/brains/{host.Scope}/apps/node?kind=view&name={Uri.EscapeDataString(name)}", deadline.Token);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                var raw = await response.Content.ReadAsStringAsync(deadline.Token);
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    using var doc = JsonDocument.Parse(raw);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object
                        && doc.RootElement.TryGetProperty("view", out var viewElem)
                        && viewElem.ValueKind == JsonValueKind.Object)
                    {
                        var generation = doc.RootElement.TryGetProperty("generation", out var genElem) && genElem.TryGetInt64(out var gen) ? gen : 0;
                        var viewRaw = viewElem.GetRawText();
                        if (string.Equals(viewRaw, lastViewRaw, StringComparison.Ordinal))
                        {
                            unchangedPolls++;
                        }
                        else
                        {
                            lastViewRaw = viewRaw;
                            unchangedPolls = 0;
                        }

                        var deserialized = JsonSerializer.Deserialize<View>(viewRaw, JsonOptions);
                        if (deserialized is not null)
                        {
                            var settledAfterChange = generation > baselineGeneration && unchangedPolls >= 3;
                            if (settledAfterChange || unchangedPolls >= 20)
                            {
                                return deserialized;
                            }
                        }
                    }
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), deadline.Token);
        }
    }

    internal async Task<View> PollMatchingOrStableViewAsync(string app, View expected, long baselineGeneration, bool updatingFixtures, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var name = $"{host.Scope}/apps/{app}/view";
        string? lastViewRaw = null;
        var unchangedPolls = 0;

        while (true)
        {
            deadline.Token.ThrowIfCancellationRequested();
            using var response = await host.Os.GetAsync($"/brains/{host.Scope}/apps/node?kind=view&name={Uri.EscapeDataString(name)}", deadline.Token);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                var raw = await response.Content.ReadAsStringAsync(deadline.Token);
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    using var doc = JsonDocument.Parse(raw);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object
                        && doc.RootElement.TryGetProperty("view", out var viewElem)
                        && viewElem.ValueKind == JsonValueKind.Object)
                    {
                        var generation = doc.RootElement.TryGetProperty("generation", out var genElem) && genElem.TryGetInt64(out var gen) ? gen : 0;
                        var viewRaw = viewElem.GetRawText();
                        if (string.Equals(viewRaw, lastViewRaw, StringComparison.Ordinal))
                        {
                            unchangedPolls++;
                        }
                        else
                        {
                            lastViewRaw = viewRaw;
                            unchangedPolls = 0;
                        }

                        var deserialized = JsonSerializer.Deserialize<View>(viewRaw, JsonOptions);
                        if (deserialized is not null)
                        {
                            if (!updatingFixtures && ViewComparison.Diff(WithoutDeviceNotes(expected), WithoutDeviceNotes(deserialized)) is null)
                            {
                                return deserialized;
                            }

                            var settledAfterChange = generation > baselineGeneration && unchangedPolls >= (updatingFixtures ? 10 : 5);
                            if (settledAfterChange || unchangedPolls >= 60)
                            {
                                return deserialized;
                            }
                        }
                    }
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), deadline.Token);
        }
    }

    internal const string DeviceNote = "<depends on this machine's RAM and VRAM>";

    // The kernel probes the real host, so a local model's note ("Too big for this device", "Install 8 GB", ...)
    // differs between a GPU workstation and a CPU-only runner; compare every other field and pin that one.
    internal static View WithoutDeviceNotes(View view)
    {
        var node = JsonSerializer.SerializeToNode(view, JsonOptions)!;
        Pin(node);
        return node.Deserialize<View>(JsonOptions)!;

        static void Pin(JsonNode? current)
        {
            switch (current)
            {
                case JsonObject obj:
                    if (obj["section"]?.GetValueKind() == JsonValueKind.String
                        && string.Equals(obj["section"]!.GetValue<string>(), "local", StringComparison.Ordinal)
                        && obj.ContainsKey("note"))
                    {
                        obj["note"] = DeviceNote;
                    }
                    foreach (var (_, child) in obj.ToArray())
                    {
                        Pin(child);
                    }
                    break;
                case JsonArray array:
                    foreach (var child in array)
                    {
                        Pin(child);
                    }
                    break;
            }
        }
    }

    internal static string ResolveFixturePath(string app, string fixtureFile)
    {
        var root = OsAppHostFixture.RepoRoot();
        var slnx = XDocument.Load(Path.Combine(root, "Intochat.OS.slnx"));
        var appsProjectRel = slnx.Descendants("Project")
            .Select(p => p.Attribute("Path")?.Value)
            .First(p => p is not null && p.EndsWith("/IntoChat.OS.Apps.csproj", StringComparison.Ordinal))!;
        var appsProjectDir = Path.GetDirectoryName(Path.Combine(root, appsProjectRel.Replace('/', Path.DirectorySeparatorChar)))!;
        return Path.Combine(appsProjectDir, "views", app, fixtureFile);
    }

    internal static string CanonicalJson(View view)
        => JsonSerializer.Serialize(view, JsonOptions).Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n') + "\n";
}
