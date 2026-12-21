using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Prompts;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Agents;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;
using IntoChat.OS.Modules.Workspace.DevBox;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Tests.Unit.Modules.Workspace;

/// <summary>
/// Focused bounded-context unit tests for <see cref="InoWorkbenchNeuron"/>, zero-Docker <see cref="NativeFigCraftEngine"/>,
/// and <see cref="LlamaCppVramFitCalculator"/> / owner seat least-privilege contracts.
/// </summary>
public sealed class InoWorkbenchFigCraftAndVramFitFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NativeFigCraftAndWindowsSync_OperatesZeroDockerOnRealIntoChatUiKitAndMutatesCopy()
    {
        var realUiKit = Path.GetFullPath(Path.Combine(FindRepoRoot(), "..", "design", "intochat-ui-kit.figcraft"));
        if (!File.Exists(realUiKit))
        {
            return;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), "ic-figcraft-native-" + Guid.NewGuid().ToString("N"));
        var workspacesDir = Path.Combine(tempDir, "workspaces");
        Directory.CreateDirectory(workspacesDir);
        try
        {
            var copyPath = Path.Combine(workspacesDir, "settings-redesign.figcraft");
            File.Copy(realUiKit, copyPath, overwrite: true);

            await using var os = TestOS.Local(o =>
            {
                o.DefaultBrain = new BrainId("designer-brain");
                var services = new ServiceCollection();
                services.Configure<ArtCraftModuleOptions>(opts =>
                {
                    opts.BaseUrl = null;
                    opts.WorkspaceMountRoot = Path.Combine(tempDir, "workspaces");
                });
                o.Services = services.BuildServiceProvider();
            });
            os.Register<ArtCraftStudioNeuron>();

            using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", new BrainId("designer-brain")));
            var studio = os.Brain.Get<IArtCraftStudio>(IArtCraftStudio.StudioKey);

            var session = await studio.Open("figcraft", Ct);
            Assert.Equal("figcraft", session.App);
            Assert.Equal("/artcraft/figcraft/index.html", session.WebUrl);

            var tools = await studio.ListTools("figcraft", ct: Ct);
            Assert.Contains(tools, static t => t.Name == "doc_inspect");
            Assert.Contains(tools, static t => t.Name == "read_code_connect");
            Assert.Contains(tools, static t => t.Name == "sync_windows_design");

            var openRes = await studio.RunTool("figcraft", "open_file", $"{{\"path\":{System.Text.Json.JsonSerializer.Serialize(copyPath)}}}", Ct);
            Assert.False(openRes.IsError, openRes.Text);
            Assert.Contains("Foundations", openRes.Text, StringComparison.Ordinal);

            var searchRes = await studio.RunTool("figcraft", "search_nodes", "{\"query\":\"InlineSave\"}", Ct);
            Assert.False(searchRes.IsError, searchRes.Text);
            Assert.Contains("InlineSave", searchRes.Text, StringComparison.OrdinalIgnoreCase);

            var connectRes = await studio.RunTool("figcraft", "read_code_connect", "{\"componentFilter\":\"InlineSave\"}", Ct);
            Assert.False(connectRes.IsError, connectRes.Text);
            Assert.Contains("UiInlineSave", connectRes.Text, StringComparison.Ordinal);
            Assert.Contains("InlineSaveField", connectRes.Text, StringComparison.Ordinal);

            var editRes = await studio.EditDocument(
                "figcraft",
                copyPath,
                "frame.create",
                "{\"name\":\"Settings · Jarvis GI Dojo\",\"width\":960,\"height\":640}",
                outputPath: copyPath,
                ct: Ct);
            Assert.StartsWith("data:image/", editRes.PreviewDataUrl, StringComparison.Ordinal);

            var verifySearch = await studio.RunTool("figcraft", "search_nodes", $"{{\"path\":{System.Text.Json.JsonSerializer.Serialize(copyPath)},\"query\":\"Jarvis GI Dojo\"}}", Ct);
            Assert.False(verifySearch.IsError, verifySearch.Text);
            Assert.Contains("Settings · Jarvis GI Dojo", verifySearch.Text, StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task InoWorkbench_PreparesIsolatedWorktreeFromAheadBase_EditsDartAndCSharp_CommitsAndPushesToOriginRemote()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ic-inowb-git-" + Guid.NewGuid().ToString("N"));
        var bareOrigin = Path.Combine(tempDir, "origin.git");
        var localRepo = Path.Combine(tempDir, "local-checkout");
        Directory.CreateDirectory(bareOrigin);
        Directory.CreateDirectory(localRepo);

        try
        {
            var runner = new SystemProcessRunner();
            await RunGitCheckedAsync(runner, bareOrigin, "init", "--bare");
            await RunGitCheckedAsync(runner, localRepo, "init", "-b", "sovereign");
            await RunGitCheckedAsync(runner, localRepo, "config", "user.name", "TestOwner");
            await RunGitCheckedAsync(runner, localRepo, "config", "user.email", "owner@test.local");
            await RunGitCheckedAsync(runner, localRepo, "remote", "add", "origin", bareOrigin);

            await File.WriteAllTextAsync(Path.Combine(localRepo, "SettingsView.dart"), "class SettingsScreen {\n  Widget build() => Container();\n}\n", Ct);
            await RunGitCheckedAsync(runner, localRepo, "add", "-A");
            await RunGitCheckedAsync(runner, localRepo, "commit", "-m", "initial commit");
            await RunGitCheckedAsync(runner, localRepo, "-c", "protocol.file.allow=always", "push", "-u", "origin", "sovereign");

            await File.WriteAllTextAsync(Path.Combine(localRepo, "LocalDraft.cs"), "namespace Demo; public sealed class LocalDraft { }\n", Ct);
            await RunGitCheckedAsync(runner, localRepo, "add", "-A");
            await RunGitCheckedAsync(runner, localRepo, "commit", "-m", "local ahead commit");

            var ownerBrain = new BrainId("owner-dev");
            var services = new ServiceCollection()
                .AddLogging()
                .AddSingleton<IProcessRunner>(runner)
                .AddSingleton(TimeProvider.System)
                .AddSingleton<DevBoxAspireLocalSupervisor>()
                .AddSingleton<ILocalDevBoxExecutor>(sp => new LocalDevBoxExecutor(
                    runner,
                    sp,
                    sp.GetRequiredService<DevBoxAspireLocalSupervisor>(),
                    TimeProvider.System,
                    NullLogger<LocalDevBoxExecutor>.Instance));

            await using var os = TestOS.Local(o =>
            {
                o.DefaultBrain = ownerBrain;
                o.Services = services.BuildServiceProvider();
            });
            os.Register<InoWorkbenchNeuron>();

            using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", ownerBrain));
            var wb = os.Brain.Get<IInoWorkbench>(IInoWorkbench.DefaultKey);

            var wt = await wb.PrepareWorktree("redesign-settings", repositoryPath: localRepo, ct: Ct);
            Assert.StartsWith("ino/redesign-settings-", wt.BranchName, StringComparison.Ordinal);
            Assert.True(Directory.Exists(wt.WorktreePath));

            var outline = await wb.DartOutline("SettingsView.dart", wt.WorktreeId, Ct);
            Assert.Contains(outline, static item => item.Name == "SettingsScreen" && item.Kind == "class");

            _ = await wb.ReplaceInFile("SettingsView.dart", "Widget build() => Container();", "Widget build() => UiInlineSave();", wt.WorktreeId, Ct);
            var primaryText = await File.ReadAllTextAsync(Path.Combine(localRepo, "SettingsView.dart"), Ct);
            Assert.Contains("Container()", primaryText, StringComparison.Ordinal);

            var commitRes = await wb.CommitAndPushWorktree(wt.WorktreeId, "feat(settings): adopt UiInlineSave from FigCraft UI Kit", pushToRemote: true, ct: Ct);
            Assert.True(commitRes.Succeeded, commitRes.Detail);
            Assert.True(commitRes.PushedToRemote, commitRes.Detail);
            Assert.Equal($"refs/heads/{wt.BranchName}", commitRes.RemoteRef);

            var lsRemote = await runner.RunAsync("git", ["show-ref", $"refs/heads/{wt.BranchName}"], bareOrigin, null, Ct);
            Assert.Equal(0, lsRemote.ExitCode);
            Assert.Contains(commitRes.CommitSha, lsRemote.Output, StringComparison.OrdinalIgnoreCase);
            Assert.True(await wb.CleanupWorktree(wt.WorktreeId, Ct));
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task VramFitCalculator_AndOwnerSeatPolicy_Guarantee100PercentPureVramOn16GbRtx5080AndLeastPrivilegeBaseline()
    {
        var rtx5080 = new Hardware(
            RamBytes: 64L * 1024 * 1024 * 1024,
            VramBytes: 16_303L * 1024 * 1024,
            Accelerators: [Accelerator.Cuda]);

        var qwen35bVerdict = LlamaCppVramFitCalculator.Evaluate(LlamaCppModels.Qwen435BA3BUncensored, 32_768, rtx5080);
        Assert.False(qwen35bVerdict.FitsPureVram);
        Assert.True(qwen35bVerdict.RequiresCpuMoeOffload);
        var args35b = LlamaCppModels.BuildServerArguments(LlamaCppModels.Qwen435BA3BUncensored, "qwen35b.gguf", null, 8081, 32_768, rtx5080);
        Assert.Contains("--cpu-moe", args35b);

        var recommended = LlamaCppVramFitCalculator.RecommendBestPureVramUncensored(rtx5080, contextWindowTokens: 16_384, preferHighThroughputMoe: true);
        Assert.NotNull(recommended);
        Assert.Equal(KnownModels.MiniCpm515BA25BUncensored.Id, recommended!.ModelId);
        Assert.True(recommended.FitsPureVram);
        Assert.False(recommended.RequiresCpuMoeOffload);
        Assert.True(recommended.EstimatedTokensPerSecondMax >= 200);

        var args15b = LlamaCppModels.BuildServerArguments(LlamaCppModels.MiniCpm515BA25BUncensored, "minicpm5.gguf", null, 8082, 16_384, rtx5080);
        Assert.DoesNotContain("--cpu-moe", args15b);
        Assert.Contains("-ngl", args15b);

        var coder14b = LlamaCppVramFitCalculator.Evaluate(LlamaCppModels.Qwen25Coder14BUncensored, 16_384, rtx5080);
        Assert.True(coder14b.FitsPureVram);
        Assert.False(coder14b.RequiresCpuMoeOffload);

        Assert.True(AIProfile.SovereignJarvis.HasDevice);
        Assert.True(AIProfile.SovereignJarvis.HasCloud);
        Assert.Equal(KnownModels.Qwen3Abliterated14B, AIProfile.SovereignJarvis.Roles[(Where.Device, ModelRole.Chat)]);
        Assert.Equal(KnownModels.Qwen3Abliterated14B, AIProfile.SovereignJarvis.Roles[(Where.Device, ModelRole.Think)]);
        Assert.Equal(KnownModels.Qwen3Abliterated14B, AIProfile.SovereignJarvis.Roles[(Where.Device, ModelRole.Fast)]);
        Assert.Equal(KnownModels.DeepSeekV41Flash, AIProfile.SovereignJarvis.Roles[(Where.Cloud, ModelRole.Chat)]);
        Assert.Equal(KnownModels.WhisperSmall, AIProfile.SovereignJarvis.Roles[(Where.Device, ModelRole.Hear)]);
        Assert.Equal(KnownModels.Kokoro82M, AIProfile.SovereignJarvis.Roles[(Where.Device, ModelRole.Speak)]);

        Assert.Equal(KnownModels.Qwen3Abliterated14B, AIProfile.Local.Roles[(Where.Device, ModelRole.Chat)]);
        Assert.Equal(KnownModels.Qwen3Abliterated14B, AIProfile.Local.Roles[(Where.Device, ModelRole.Think)]);
        Assert.Equal(KnownModels.Qwen3Abliterated14B, AIProfile.Local.Roles[(Where.Device, ModelRole.Fast)]);
        Assert.Equal(KnownModels.WhisperLargeV3Turbo, AIProfile.Local.Roles[(Where.Device, ModelRole.Hear)]);
        Assert.Equal(KnownModels.Kokoro82M, AIProfile.Local.Roles[(Where.Device, ModelRole.Speak)]);
        Assert.Equal(KnownModels.EmbeddingGemma, AIProfile.Local.Roles[(Where.Device, ModelRole.Embed)]);
        Assert.Equal(KnownModels.Qwen3Abliterated14B.Id, ModelPreset.LocalSelfHosted.Roles[ModelRole.Chat]);
        Assert.Equal(KnownModels.Qwen3Abliterated14B.Id, ModelPreset.LocalSelfHosted.Roles[ModelRole.Think]);
        Assert.Equal(KnownModels.Qwen3Abliterated14B.Id, ModelPreset.LocalSelfHosted.Roles[ModelRole.Fast]);
        Assert.Equal(AiProvider.Ollama, ModelPreset.LocalSelfHosted.PrimaryProvider);
        Assert.Equal(KnownModels.Kokoro82M.Id, ModelPreset.LocalSelfHosted.Roles[ModelRole.Speak]);

        var inoDef = InoAssistantDefinition.For(settings: null);
        Assert.NotNull(inoDef);
        Assert.Null(typeof(IntoChat.OS.Modules.AI.Agents.AgentDefinition).GetProperty("Contracts"));
        var agentContracts = (await AgentSurfaceProbe.OwnerAgentContractsAsync(ct: Ct)).Select(static type => type.FullName!).ToArray();
        Assert.Contains(typeof(IInoWorkbench).FullName!, agentContracts);
        Assert.Contains(typeof(IResonanceField).FullName!, agentContracts);
    }

    private static async Task RunGitCheckedAsync(SystemProcessRunner runner, string workDir, params string[] args)
    {
        var res = await runner.RunAsync("git", args, workDir, new Dictionary<string, string> { ["GIT_TERMINAL_PROMPT"] = "0" }, Ct);
        Assert.True(res.ExitCode == 0, $"git {string.Join(' ', args)} failed ({res.ExitCode}): {res.Error} {res.Output}");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, ".git")) || File.Exists(Path.Combine(dir.FullName, ".git")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        return Environment.CurrentDirectory;
    }
}
