using System.Text;
using IntoChat.Invocation;
using IntoChat.Modules.Flutter.Screens;
using IntoChat.Neurons;
using IntoChat.UI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Modules.AI.Agents.Context;

[GenerateSerializer, Alias("ui.introspector.state")]
[ExportableState]
internal sealed partial record UiIntrospectorState
{
    [Id(0)] public long Revision { get; init; }
}

[Neuron(IUiIntrospector.NeuronType, State = "ui-introspector")]
internal sealed partial class UiIntrospectorNeuron(ILogger<UiIntrospectorNeuron>? logger = null)
    : Neuron<UiIntrospectorState>, IUiIntrospector
{
    private const int MaxOpenScreens = 8;
    private const int MaxViewJsonChars = 4_000;
    private const int MaxSummaryNodes = 12;
    private const int MaxContextSummaryChars = 2_400;

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<UiIntrospectorNeuron>.Instance;

    private NeuronId DirectoryId => new(Id.Brain, IScreenDirectory.TypeName, "main");

    public async Task<UiScreenSnapshot?> InspectScreen(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId) || !Implements<IScreenDirectory>(DirectoryId))
        {
            return null;
        }

        try
        {
            return Snapshot(await Get<IScreenDirectory>(DirectoryId).Read(appId.Trim()));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnReadingScreen(_logger, error);
            return null;
        }
    }

    public async Task<UiScreenSnapshot[]> InspectOpenScreens()
    {
        if (!Implements<IScreenDirectory>(DirectoryId))
        {
            return [];
        }

        ScreenSummary[] summaries;
        try
        {
            summaries = await Get<IScreenDirectory>(DirectoryId).List();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnListingScreens(_logger, error);
            return [];
        }

        var screens = new List<UiScreenSnapshot>();
        foreach (var summary in summaries.Where(s => s.OpenInWorkspace).OrderByDescending(s => s.Focused).ThenBy(s => s.AppId, StringComparer.Ordinal).Take(MaxOpenScreens))
        {
            if (await InspectScreen(summary.AppId) is { } screen)
            {
                screens.Add(screen);
            }
        }

        return [.. screens];
    }

    public async Task<UiIntrospectionReport> SyncContext(string contextKey = IUiIntrospector.DefaultContextKey)
    {
        var normalizedKey = string.IsNullOrWhiteSpace(contextKey) ? IUiIntrospector.DefaultContextKey : StripBrainPrefix(contextKey.Trim());
        var screens = await InspectOpenScreens();
        var summary = BuildContextSummary(screens);
        var contextNeuron = Get<IAgentContext>(new NeuronId(Id.Brain, "agent-context", normalizedKey));
        await contextNeuron.Upsert(new ContextEntry("ui.introspector", summary, [typeof(IUiIntrospector).FullName!]));
        var next = State with { Revision = State.Revision + 1 };
        await Save(next, new UiIntrospectorSynced(Id.FullKey(), next.Revision, screens.Length));
        return new UiIntrospectionReport { Revision = next.Revision, Screens = screens, ContextSummary = summary };
    }

    private string StripBrainPrefix(string key)
    {
        var prefix = Id.Brain.Value + "/";
        return key.StartsWith(prefix, StringComparison.Ordinal) ? key[prefix.Length..] : key;
    }

    private static UiScreenSnapshot? Snapshot(ScreenSnapshot? screen)
    {
        if (screen is null)
        {
            return null;
        }

        var nodes = screen.Controls.Select(c => new UiScreenNode(c.Key, c.Kind, c.Label, c.Value)).ToArray();
        var viewJson = screen.View is null ? "" : Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(screen.View, typeof(View)));
        return new UiScreenSnapshot
        {
            AppId = screen.AppId,
            Title = screen.Title,
            Kind = screen.Kind,
            Generation = screen.Generation,
            Nodes = nodes,
            ViewJson = viewJson.Length <= MaxViewJsonChars ? viewJson : viewJson[..MaxViewJsonChars] + "...",
            Summary = Summarize(nodes),
        };
    }

    private static string Summarize(UiScreenNode[] nodes)
    {
        if (nodes.Length == 0)
        {
            return "no keyed nodes";
        }

        var parts = nodes.Take(MaxSummaryNodes).Select(n => n.Value is null
            ? $"{n.Key}={n.Kind} \"{n.Label}\""
            : $"{n.Key}={n.Kind} \"{n.Label}\" value=\"{(n.Value.Length <= 32 ? n.Value : n.Value[..29] + "...")}\"");
        return string.Join("; ", parts) + (nodes.Length > MaxSummaryNodes ? $"; +{nodes.Length - MaxSummaryNodes} more" : "");
    }

    private static string BuildContextSummary(UiScreenSnapshot[] screens)
    {
        var sb = new StringBuilder();
        sb.AppendLine("[Live UI Introspection]").Append("Open screens (").Append(screens.Length).AppendLine("):");
        foreach (var screen in screens)
        {
            sb.Append("- ").Append(screen.AppId).Append(" \"").Append(screen.Title).Append("\" (").Append(screen.Kind)
                .Append(", generation ").Append(screen.Generation).Append("): ").AppendLine(screen.Summary);
        }

        var full = sb.ToString().TrimEnd();
        return full.Length <= MaxContextSummaryChars ? full : full[..(MaxContextSummaryChars - 3)] + "...";
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "reading a screen through the screen directory")]
    private static partial void WarnReadingScreen(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "listing screens through the screen directory")]
    private static partial void WarnListingScreens(ILogger logger, Exception exception);
}
