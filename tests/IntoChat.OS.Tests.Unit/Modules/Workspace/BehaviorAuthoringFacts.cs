using DigitalBrain;
using DigitalBrain.Scripting;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.Modules.Workspace.Behaviors;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.Workspace;

public sealed class BehaviorAuthoringFacts
{
    private static readonly BrainId OwnerBrain = new("owner-behavior-authoring");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ProposeScriptReturnsRealRoslynDiagnosticsForInvalidSyntax()
    {
        await using var os = TestOS.Local(o => o.DefaultBrain = OwnerBrain);
        os.Register<BehaviorAuthoringNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var outcome = await os.Brain.Get<IBehaviorAuthoring>().ProposeScript(
            new BehaviorScriptProposal(
                ScriptId: "custom/broken",
                Title: "Broken Script",
                WhatItDoes: "Should fail Roslyn compilation",
                TriggerSummary: "never",
                CSharpSource: "var x = ; // syntax error"),
            Ct);

        Assert.False(outcome.Compiled);
        Assert.Null(outcome.PendingPlanId);
        Assert.Contains(outcome.Diagnostics, static d => d.Contains("CS", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProposeApproveMountAndTriggerMutatesRealLiveChartNeuron()
    {
        var services = new ServiceCollection()
            .AddSingleton<ISimulatedScriptRunner>(new DigitalBrain.Runtime.Synapses.SimulationScriptRunner())
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<BehaviorAuthoringNeuron>();
        os.Register<BehaviorHostNeuron>();
        os.Register<LiveChartWriterNeuron>();
        os.Register<LiveChartNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        const string elonTrackerSource = """
            using DigitalBrain;
            using IntoChat.OS.Modules.Behaviors;

            await foreach (var ev in Brain.On<SocialPostReceived>(ct: ct))
            {
                if (ev.Signal.Author.Contains("elon", StringComparison.OrdinalIgnoreCase))
                {
                    await Brain.Get<ILiveChartWriter>().AppendPoint("elon-posts", ev.Signal.PostId, 1.0, ev.Signal.TextPreview, ct);
                }
            }
            """;

        var authoring = os.Brain.Get<IBehaviorAuthoring>();
        var outcome = await authoring.ProposeScript(
            new BehaviorScriptProposal(
                ScriptId: "custom/elon-tracker",
                Title: "Elon X Tracker",
                WhatItDoes: "Appends a live chart point whenever Elon posts",
                TriggerSummary: "SocialPostReceived",
                CSharpSource: elonTrackerSource),
            Ct);

        Assert.True(outcome.Compiled, string.Join("; ", outcome.Diagnostics));
        Assert.NotNull(outcome.PendingPlanId);
        Assert.NotNull(outcome.Sha256);

        var approved = await authoring.ApprovePlan(outcome.PendingPlanId!, Ct);
        Assert.True(approved);

        var mounted = await os.Brain.Get<IBehaviorHost>().ListMounted(Ct);
        Assert.Contains(mounted, static m => m.ScriptId == "custom/elon-tracker");

        await os.Brain.Publish(new SocialPostReceived("x", "@elonmusk", "post-42", "Mars update", DateTimeOffset.UtcNow), Ct);

        // Wait briefly for reactive script to append to LiveChartNeuron
        var chart = os.Get<ILiveChartControl>(new NeuronId(OwnerBrain, "control.liveChart", "elon-posts"));
        string? renderedJson = null;
        for (var i = 0; i < 40; i++)
        {
            var rendered = await chart.Read();
            if (rendered is not null)
            {
                var json = System.Text.Json.JsonSerializer.Serialize(rendered);
                if (json.Contains("post-42", StringComparison.Ordinal))
                {
                    renderedJson = json;
                    break;
                }
            }
            await Task.Delay(50, Ct);
        }

        Assert.NotNull(renderedJson);
        Assert.Contains("post-42", renderedJson, StringComparison.Ordinal);
    }
}
