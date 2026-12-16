using System.IO.Compression;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.UI.Controls;
using IntoChat.CreativeStudio;
using IntoChat.CreativeStudio.Screens;
using IntoChat.OS.Apps.Tests.Unit;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.UI;
using IntoChat.OS.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Components.CreativeStudio;

public sealed class CreativeStudioComponentFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static IEnumerable<TheoryDataRow<ScreenOperationCase>> CreativeStudioOperations
        => ScreenBaseline.Cases(typeof(CreativeStudioApp), os =>
        {
            os.RegisterCatalog();
            os.Register(typeof(UiModule).Assembly);
            os.Register(typeof(CreativeStudioApp).Assembly);
        });

    [Theory, MemberData(nameof(CreativeStudioOperations))]
    public Task CreativeStudioScreenBaseline(ScreenOperationCase operation) => ScreenBaseline.RunAsync(operation);

    [Fact]
    public void CreativeStudioModule_registers_shipped_experience_and_egress_without_duplicate_compiled_apps()
    {
        var services = new ServiceCollection();
        CreativeStudioModule.ConfigureServices(services, new ConfigurationBuilder().Build());
        using var sp = services.BuildServiceProvider();

        var registrations = sp.GetServices<CompiledAppsRegistration>().ToArray();
        Assert.Empty(registrations);
        Assert.Contains(
            sp.GetServices<ShippedSkillRegistration>(),
            static r => r.Bundle.Manifest.SkillId == CreativeStudioSkill.Id);
        Assert.NotNull(sp.GetService<DigitalBrain.Capabilities.Http.IEgress>());
    }

    [Fact]
    public void CreativeStudioApp_AggregateExplorer_verifies_studio_multiplexing_and_rule_guards()
    {
        var graph = AggregateExplorer<CreativeStudioAppState>.ExploreScreen<CreativeStudioApp>(maxStates: 32);
        graph.EnsureHealthy();

        Assert.True(graph.IsHealthy);
        Assert.Contains(graph.AcceptedTransitions, t => t.Command.Contains("SwitchStudio(\"photocraft\")", StringComparison.Ordinal));
        Assert.Contains(graph.AcceptedTransitions, t => t.Command.Contains("SwitchStudio(\"filmcraft\")", StringComparison.Ordinal));
        Assert.Contains(graph.AcceptedTransitions, t => t.Command.Contains("SwitchStudio(\"vectorcraft\")", StringComparison.Ordinal));
        Assert.Contains(graph.AcceptedTransitions, t => t.Command.Contains("SwitchStudio(\"deckcraft\")", StringComparison.Ordinal));
        Assert.Contains(graph.AcceptedTransitions, t => t.Command.Contains("SwitchStudio(\"gridcraft\")", StringComparison.Ordinal));
        Assert.Contains(graph.AcceptedTransitions, t => t.Command.Contains("SwitchExecutionMode(\"mcp\")", StringComparison.Ordinal));
        Assert.Contains(graph.AcceptedTransitions, t => t.Command.Contains("ToggleLayerByIndex(0)", StringComparison.Ordinal));
        Assert.Contains(graph.RejectedTransitions, t => t.BrokenRules.Contains("unsupported_studio"));
        Assert.Contains(graph.RejectedTransitions, t => t.BrokenRules.Contains("invalid_execution_mode"));
        Assert.Contains(graph.RejectedTransitions, t => t.BrokenRules.Contains("layer_out_of_range"));
    }

    [Fact]
    public async Task CreativeStudioApp_multiplexes_all_17_studios_on_demand_without_dock_clutter()
    {
        Assert.Null(CreativeStudioApp.Bundle.Manifest.Dock);
        Assert.True(CreativeStudioApp.Bundle.Manifest.Studio);

        await using var os = TestOS.Local();
        os.RegisterCatalog();
        os.Register(typeof(UiModule).Assembly);
        os.Register(typeof(CreativeStudioApp).Assembly);
        var installed = await os.Install<CreativeStudioApp>();

        Assert.Equal("artcraft", installed.App.State.ActiveStudioId);
        Assert.Equal(17, ArtCraftCatalog.All.Count);

        foreach (var studio in ArtCraftCatalog.All)
        {
            await installed.Request("switch-studio", new CreativeStudioSwitchStudio(studio.Id));
            Assert.Equal(studio.Id, installed.App.State.ActiveStudioId);
            Assert.Equal(studio.StaticWebPath, installed.App.State.WebUrl);
            Assert.Equal($"neuron://local/mcp/{studio.Id}", installed.App.State.McpEndpointUri);

            var wasmView = installed.App.Render();
            var wasmJson = JsonSerializer.Serialize(wasmView, RuntimeProtocol.OptionsFor(typeof(View)));
            Assert.DoesNotContain("\"tone\":\"working\"", wasmJson, StringComparison.Ordinal);
            Assert.DoesNotContain("Bundle: Cached", wasmJson, StringComparison.Ordinal);
            Assert.DoesNotContain("run-default", wasmJson, StringComparison.Ordinal);

            if (string.Equals(studio.Id, ArtCraftCatalog.HubId, StringComparison.Ordinal))
            {
                Assert.DoesNotContain("\"kind\":\"webBrowser\"", wasmJson, StringComparison.Ordinal);
                Assert.Contains("Photo", wasmJson, StringComparison.Ordinal);
                Assert.Contains("Video", wasmJson, StringComparison.Ordinal);
                Assert.Contains("Vector, Layout", wasmJson, StringComparison.Ordinal);
                Assert.Contains("3D, CAD", wasmJson, StringComparison.Ordinal);
                Assert.Contains("hub-search", wasmJson, StringComparison.Ordinal);
                Assert.Contains("studio-photocraft", wasmJson, StringComparison.Ordinal);
            }
            else
            {
                Assert.Contains("\"kind\":\"webBrowser\"", wasmJson, StringComparison.Ordinal);
                Assert.Contains("studio-artcraft", wasmJson, StringComparison.Ordinal);
                Assert.Contains("studio-picker", wasmJson, StringComparison.Ordinal);
                Assert.DoesNotContain("\"key\":\"studio-vectorcraft\"", wasmJson, StringComparison.Ordinal);
            }
        }

        // Hub search filters studios cleanly and studio-picker ComboBox child switches active studio.
        await installed.Request("switch-studio", new CreativeStudioSwitchStudio(ArtCraftCatalog.HubId));
        await installed.Request("search", new CreativeStudioSearch("lumetri-no-match"));
        var emptyHubJson = JsonSerializer.Serialize(installed.App.Render(), RuntimeProtocol.OptionsFor(typeof(View)));
        Assert.Contains("No matching craft studios", emptyHubJson, StringComparison.Ordinal);
        await installed.Request("search", new CreativeStudioSearch(string.Empty));

        await installed.Request("switch-studio", new CreativeStudioSwitchStudio("photocraft"));
        using (os.Edge.Enter(os.Edge.Person("local", "local", new BrainId("local"))))
        {
            await installed.Screen.Dispatch(new Command(
                CreativeStudioView.StudioPickerKey,
                "control.select",
                JsonSerializer.SerializeToElement(new DigitalBrain.UI.Commands.Select("deckcraft"), JsonSerializerOptions.Web)));
            await os.Idle();
        }
        Assert.Equal("deckcraft", installed.App.State.ActiveStudioId);

        // Switching to mcp mode renders studio-specific native controls for PhotoCraft and FilmCraft.
        await installed.Request("switch-mode", new CreativeStudioSwitchMode("mcp"));
        await installed.Request("switch-studio", new CreativeStudioSwitchStudio("photocraft"));
        var photoJson = JsonSerializer.Serialize(installed.App.Render(), RuntimeProtocol.OptionsFor(typeof(View)));
        Assert.Contains("preset-warm", photoJson, StringComparison.Ordinal);
        Assert.Contains("preset-cutout", photoJson, StringComparison.Ordinal);
        Assert.Contains("toggle-layer-0", photoJson, StringComparison.Ordinal);
        Assert.Contains("mode-wasm-ui", photoJson, StringComparison.Ordinal);

        await installed.Request("toggle-layer", new CreativeStudioToggleLayer(LayerIndex: 0));
        Assert.StartsWith("[Hidden] ", installed.App.State.LayersOrTracks[0], StringComparison.Ordinal);

        await installed.Request("switch-studio", new CreativeStudioSwitchStudio("filmcraft"));
        var filmJson = JsonSerializer.Serialize(installed.App.Render(), RuntimeProtocol.OptionsFor(typeof(View)));
        Assert.Contains("tool-razor", filmJson, StringComparison.Ordinal);
        Assert.Contains("tool-lumetri", filmJson, StringComparison.Ordinal);
        Assert.Contains("export-mp4", filmJson, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/work/hero-poster.psd", "photocraft")]
    [InlineData("/work/launch-cut.fcproj", "filmcraft")]
    [InlineData("/work/logo-mark.svg", "vectorcraft")]
    [InlineData("/work/q4-board.pptx", "deckcraft")]
    [InlineData("/work/forecast.xlsx", "gridcraft")]
    [InlineData("/work/spec.pdf", "pdfcraft")]
    [InlineData("/work/scene.glb", "solidcraft")]
    public async Task CreativeStudioApp_switches_active_studio_by_file_extension(string documentPath, string expectedStudioId)
    {
        await using var os = TestOS.Local();
        os.RegisterCatalog();
        os.Register(typeof(CreativeStudioApp).Assembly);
        var installed = await os.Install<CreativeStudioApp>();

        await installed.Request("open", new CreativeStudioOpen(Document: documentPath));

        Assert.Equal(expectedStudioId, installed.App.State.ActiveStudioId);
        Assert.Equal(documentPath, installed.App.State.ActiveDocument);
    }

    [Fact]
    public async Task ArtCraftWasmBundleManager_reports_bundle_status_and_installs_over_IEgress()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "creative-studio-wasm-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.Equal(WasmBundleStatus.Builtin, ArtCraftWasmBundleManager.GetBundleStatus("artcraft", tempRoot));
            Assert.Equal(WasmBundleStatus.Builtin, ArtCraftWasmBundleManager.GetBundleStatus("solidcraft", tempRoot));
            Assert.Equal(WasmBundleStatus.OnDemand, ArtCraftWasmBundleManager.GetBundleStatus("photocraft", tempRoot));

            var zipBytes = BuildSampleWasmZip("PhotoCraft WASM");
            var handler = new StubHttpHandler(zipBytes);
            var egress = new HandlerEgress(handler);

            var installed = await ArtCraftWasmBundleManager.EnsureInstalledAsync("photocraft", tempRoot, egress, Ct);
            Assert.True(installed.Installed);
            Assert.Equal(WasmBundleStatus.Cached, installed.Status);
            Assert.NotNull(installed.DirectoryPath);
            Assert.True(File.Exists(Path.Combine(installed.DirectoryPath!, "index.html")));
            Assert.Equal(WasmBundleStatus.Cached, ArtCraftWasmBundleManager.GetBundleStatus("photocraft", tempRoot));
            Assert.Equal(1, handler.CallCount);

            // Second call reads cache without hitting IEgress.
            var cached = await ArtCraftWasmBundleManager.EnsureInstalledAsync("photocraft", tempRoot, egress, Ct);
            Assert.True(cached.Installed);
            Assert.Equal(WasmBundleStatus.Cached, cached.Status);
            Assert.Equal(1, handler.CallCount);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void CreativeStudioSkill_exposes_canonical_descriptor_feature_spec_and_4_behavior_scripts()
    {
        var descriptor = CreativeStudioSkill.Descriptor;
        Assert.Equal("intochat/creative-studio", descriptor.Id);
        Assert.Equal("Creative Studio", descriptor.Title);
        Assert.Equal(typeof(CreativeStudioApp), descriptor.AppScreenType);
        Assert.Equal("creative-studio", descriptor.AppBundle.Name);

        var featureSpec = descriptor.ReadFeatureSpec();
        Assert.Contains("Feature: Creative Studio Experience Pack", featureSpec, StringComparison.Ordinal);
        Assert.Contains("@creative-director", featureSpec, StringComparison.Ordinal);
        Assert.Contains("@brand-designer", featureSpec, StringComparison.Ordinal);
        Assert.Contains("@motion-director", featureSpec, StringComparison.Ordinal);
        Assert.Contains("@deck-producer", featureSpec, StringComparison.Ordinal);

        Assert.Equal(4, descriptor.Scripts.Count);
        string[] expectedHandles = ["@creative-director", "@brand-designer", "@motion-director", "@deck-producer"];
        Assert.Equal(expectedHandles, descriptor.Scripts.Select(static s => s.Handle));

        foreach (var script in descriptor.Scripts)
        {
            var source = script.ReadSource();
            Assert.False(string.IsNullOrWhiteSpace(source));
            Assert.Contains("Brain.On<ExperienceRequestRouted>", source, StringComparison.Ordinal);
            Assert.Equal(64, script.ComputeSha256().Length);
        }

        var brandSource = descriptor.Scripts.Single(static s => s.FileName == "brand-designer.cs").ReadSource();
        Assert.Contains("IMarkdrawCanvas", brandSource, StringComparison.Ordinal);

        var bundle = descriptor.ToSkillBundle();
        Assert.Equal("intochat/creative-studio", bundle.Manifest.SkillId);
        Assert.Equal("intochat", bundle.Manifest.Publisher);
        Assert.Equal(4, bundle.Scripts.Length);
        Assert.Single(bundle.FeatureFiles);
        Assert.Equal([CreativeStudioApp.AppName], bundle.Manifest.ScreenAppKeys!);
        Assert.Contains("ai.llm", bundle.Manifest.RequiredEntityContracts);
        Assert.Contains("conversation", bundle.Manifest.RequiredEntityContracts);
        Assert.Contains("apps.artcraft-engine", bundle.Manifest.RequiredEntityContracts);
        Assert.Contains("control.canvas", bundle.Manifest.RequiredEntityContracts);
        Assert.Single(bundle.OwnerRules!);
        Assert.Equal(64, bundle.Sha256.Length);
        Assert.True(SkillBundleSigning.VerifyBundleSignature(bundle, out _));
        Assert.True(BundlePrivacyAndSafetyScanner.Scan(bundle, requireSigned: true, requireFeatureFiles: true).Passed);
    }

    [Fact]
    public void CreativeStudioSkill_scripts_compile_with_AppPackageCompiler_and_use_warm_palette_and_ILLM()
    {
        _ = typeof(UiModule).Assembly;
        _ = typeof(ILLM).Assembly;
        _ = typeof(IArtCraftEngine).Assembly;
        _ = typeof(IConversation).Assembly;
        _ = typeof(CreativeStudioModule).Assembly;

        var bannedIndigo = "#6366F1";
        var bannedViolet = "#8B5CF6";

        foreach (var script in CreativeStudioSkill.Scripts)
        {
            var source = script.ReadSource();
            var lineCount = source.Split('\n').Length;
            Assert.InRange(lineCount, 30, 75);
            Assert.DoesNotContain(bannedIndigo, source, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(bannedViolet, source, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("IBehaviorScript", source, StringComparison.Ordinal);
            Assert.DoesNotContain("[Neuron", source, StringComparison.Ordinal);
            Assert.DoesNotContain("\"__", source, StringComparison.Ordinal);

            var compiled = AppPackageCompiler.Shared.CompileBehaviorScript(script.ScriptId, source);
            Assert.True(compiled.Succeeded, $"Expected '{script.ScriptId}' to compile: {string.Join("; ", compiled.Errors)}");
            Assert.True(compiled.Capabilities.IsValid, string.Join("; ", compiled.Capabilities.ValidationErrors));
            Assert.Contains("ai.llm", compiled.Capabilities.ScopedContracts);
            Assert.Contains("conversation", compiled.Capabilities.ScopedContracts);
            Assert.Contains("conversation.experience-routed", compiled.Capabilities.SubscribedSignals);
        }

        var brandSource = CreativeStudioSkill.Scripts.Single(static s => s.FileName == "brand-designer.cs").ReadSource();
        Assert.Contains("#C96442", brandSource, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("#D97706", brandSource, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("#3D7A5A", brandSource, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CreativeStudioSkill_executes_end_to_end_on_BehaviorHostNeuron_without_self_loop()
    {
        DeterministicCreativeLlmNeuron.Reset();
        var brain = new BrainId("owner");
        var services = new ServiceCollection()
            .AddSingleton<ISecretRedactor>(NoopSecretRedactor.Instance)
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = brain;
            o.Services = services;
        });
        os.RegisterCatalog();
        os.Register(typeof(UiModule).Assembly, [typeof(UiModule)]);
        os.Register<ConversationNeuron>();
        os.Register<DeterministicCreativeLlmNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        var host = os.Get<IBehaviorHost>(new NeuronId(brain, "behavior.host", IBehaviorHost.DefaultKey));

        foreach (var script in CreativeStudioSkill.Scripts)
        {
            var mount = await host.Mount(script.ScriptId, script.ReadSource(), script.ComputeSha256(), CreativeStudioSkill.Id, Ct);
            Assert.True(mount.Succeeded, string.Join("; ", mount.Errors));
        }

        using var streamCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await using var repliesStream = os.Brain.On<AssistantReplyPosted>(ct: streamCts.Token).GetAsyncEnumerator(streamCts.Token);
        await using var routedStream = os.Brain.On<ExperienceRequestRouted>(ct: streamCts.Token).GetAsyncEnumerator(streamCts.Token);

        await os.Brain.Publish(
            new ExperienceRequestRouted(
                ConversationId.Parse("main"),
                new EntryId("brief-1"),
                "into-chat/creative-studio",
                "Launch Q4 Nordic AI brand campaign"),
            Ct);

        var receivedReplies = new List<AssistantReplyPosted>();
        for (var i = 0; i < 4; i++)
        {
            Assert.True(await repliesStream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10), Ct));
            receivedReplies.Add(repliesStream.Current.Signal);
        }

        var receivedRoutes = new List<ExperienceRequestRouted>();
        for (var i = 0; i < 4; i++)
        {
            Assert.True(await routedStream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10), Ct));
            receivedRoutes.Add(routedStream.Current.Signal);
        }

        await os.Idle();

        // Verify zero self-loop: no extra replies or routed signals arrive after the 1 director + 3 specialist dispatches.
        var extraReplyTask = repliesStream.MoveNextAsync().AsTask();
        var extraRouteTask = routedStream.MoveNextAsync().AsTask();
        await os.Idle();
        Assert.False(extraReplyTask.IsCompleted);
        Assert.False(extraRouteTask.IsCompleted);
        await streamCts.CancelAsync();
        try { await extraReplyTask; } catch (OperationCanceledException) { }
        try { await extraRouteTask; } catch (OperationCanceledException) { }

        Assert.Equal(1, DeterministicCreativeLlmNeuron.ClassifyCalls);
        Assert.Equal(3, DeterministicCreativeLlmNeuron.AskCalls);

        string[] expectedAgents = ["brand-designer", "creative-director", "deck-producer", "motion-director"];
        string[] expectedRoutes = ["brand-designer", "deck-producer", "into-chat/creative-studio", "motion-director"];
        Assert.Equal(expectedAgents, receivedReplies.Select(static r => r.AgentHandle).Order(StringComparer.Ordinal));
        Assert.Equal(expectedRoutes, receivedRoutes.Select(static r => r.ExperienceId).Order(StringComparer.Ordinal));

        var canvasRaw = await ((IBrainObserver)os).State(new NeuronId(brain, "control.canvas", "creative-studio-moodboard"), Ct);
        Assert.NotNull(canvasRaw);
        var canvasState = canvasRaw!.Value.Deserialize<CanvasState>(RuntimeProtocol.OptionsFor(typeof(CanvasState)))!;
        Assert.Equal(4, canvasState.Elements.Count);
        Assert.Contains(canvasState.Elements, static e => e.Color == "#C96442");
        Assert.Contains(canvasState.Elements, static e => e.Color == "#D97706");
        Assert.Contains(canvasState.Elements, static e => e.Color == "#3D7A5A");
        Assert.Single(canvasState.Edges);

        var mounted = await host.ListMounted(Ct);
        Assert.Equal(4, mounted.Length);
        Assert.All(mounted, m =>
        {
            Assert.Equal(BehaviorMountStatus.Running, m.Status);
            Assert.Null(m.LastError);
        });
    }

    [Fact]
    public async Task FeatureCatalog_excludes_creative_studio_from_BootSet_and_Listings_while_keeping_Find_compiled()
    {
        var services = new ServiceCollection();
        CreativeStudioModule.ConfigureServices(services, new ConfigurationBuilder().Build());
        using var sp = services.BuildServiceProvider();

        var catalog = FeatureCatalog.From(sp);
        var bootSet = await catalog.BootSet();
        Assert.DoesNotContain(bootSet, item => string.Equals(item.Name, CreativeStudioApp.AppName, StringComparison.OrdinalIgnoreCase));

        var listings = await catalog.Listings();
        Assert.DoesNotContain(listings, item => string.Equals(item.Name, CreativeStudioApp.AppName, StringComparison.OrdinalIgnoreCase));

        var found = await catalog.Find(ShippedApps.Publisher, CreativeStudioApp.AppName);
        Assert.NotNull(found);
        Assert.Equal(CreativeStudioApp.AppName, found!.Name);
        Assert.False(string.IsNullOrWhiteSpace(found.CompiledType));
    }

    private static byte[] BuildSampleWasmZip(string title)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry("index.html");
            using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
            writer.Write($"<!doctype html><html><head><title>{title}</title></head><body>{title}</body></html>");
        }

        return ms.ToArray();
    }

    private sealed class StubHttpHandler(byte[] payload) : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(payload),
            };
            return Task.FromResult(response);
        }
    }

    [Neuron("ai.llm"), StatelessNeuron]
    private sealed class DeterministicCreativeLlmNeuron : Neuron, ILLM
    {
        private static int _classifyCalls;
        private static int _askCalls;

        public static int ClassifyCalls => Volatile.Read(ref _classifyCalls);
        public static int AskCalls => Volatile.Read(ref _askCalls);

        public static void Reset()
        {
            Volatile.Write(ref _classifyCalls, 0);
            Volatile.Write(ref _askCalls, 0);
        }

        public Task<ModelDescriptor> Describe(ModelSelection? selection = null)
            => throw new NotSupportedException();

        public Task<InferenceResult> Generate(InferenceRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public async IAsyncEnumerable<InferenceUpdate> GenerateStreaming(InferenceRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var prompt = request.Messages.LastOrDefault(static m => m.Role == "user")?.Content.OfType<AiText>().FirstOrDefault()?.Text ?? string.Empty;
            await foreach (var chunk in StreamAsync(prompt, null, request.Model, cancellationToken))
            {
                yield return new InferenceUpdate("assistant", [new AiText(chunk)], null, null, null, null, request.Model?.Model);
            }
        }

        public Task<string> Ask(string prompt, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _askCalls);
            return Task.FromResult($"Warm direction: {prompt[..Math.Min(48, prompt.Length)]}");
        }

        public async IAsyncEnumerable<string> StreamAsync(
            string prompt,
            string? systemPrompt = null,
            ModelSelection? model = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return prompt;
            await Task.Yield();
        }

        public Task<string> ClassifyJson(string prompt, string jsonSchema, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _classifyCalls);
            return Task.FromResult("""
                {
                  "summary": "Decomposed Nordic AI campaign into Brand, Motion, and Deck tracks.",
                  "tracks": [
                    { "specialist": "brand-designer", "brief": "Warm terracotta identity and moodboard" },
                    { "specialist": "motion-director", "brief": "30s launch cut with warm Lumetri grade" },
                    { "specialist": "deck-producer", "brief": "Board deck and PDF/X-4 collateral" }
                  ]
                }
                """);
        }
    }

    private sealed class NoopSecretRedactor : ISecretRedactor
    {
        public static readonly NoopSecretRedactor Instance = new();

        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);

        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }
}
