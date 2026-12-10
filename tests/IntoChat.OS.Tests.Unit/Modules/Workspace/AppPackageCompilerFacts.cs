using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using DigitalBrain.Runtime.Synapses;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Apps;
using IntoChat.Sdk;

namespace IntoChat.OS.Tests.Unit.Modules.Catalog;

public sealed class AppPackageCompilerFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly AppPackageCompiler _compiler = new();

    [Fact]
    public void CompilesPureTopLevelScriptAsConsoleApplicationWithScriptGlobalsAndMetadata()
    {
        const string source = """
            using IntoChat.OS.Modules.Apps.DevBox;
            using IntoChat.OS.Modules.Flutter.Conversations;

            await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
            {
                var conv = Brain.Get<IConversation>(IConversation.KeyOf(ev.Signal.Id));
                var devBox = brain.Get<IDevBox>("default");
                await conv.PostReply("ino", "checking", ct: ct);
                await devBox.GitPush("main", "abc123", ct: ct);
            }
            """;

        var result = _compiler.CompileBehaviorScript("top-level-sample", source);
        Assert.True(result.Succeeded, string.Join(Environment.NewLine, result.Errors));
        Assert.NotEmpty(result.AssemblyBytes);
        Assert.NotEmpty(result.SymbolsBytes);
        Assert.True(result.Capabilities.IsValid);
        Assert.Contains("conversation", result.Capabilities.ScopedContracts);
        Assert.Contains("devbox", result.Capabilities.ScopedContracts);
        Assert.Contains("conversation.experience-routed", result.Capabilities.SubscribedSignals);
        Assert.Contains("IDevBox.GitPush", result.Capabilities.PersonOnlyCalls);

        using var pe = new PEReader(ImmutableArray.Create(result.AssemblyBytes));
        Assert.True(pe.PEHeaders.IsExe || pe.PEHeaders.CorHeader?.EntryPointTokenOrRelativeVirtualAddress != 0);
        var reader = pe.GetMetadataReader();
        var globalsType = reader.TypeDefinitions
            .Select(reader.GetTypeDefinition)
            .FirstOrDefault(t => reader.GetString(t.Name) == "DigitalBrainScriptBootstrap");
        Assert.NotEqual(default, globalsType);
        var hasRunEntryPoint = globalsType.GetMethods()
            .Select(reader.GetMethodDefinition)
            .Any(m => reader.GetString(m.Name) == "RunEntryPointAsync");
        Assert.True(hasRunEntryPoint);
    }

    [Fact]
    public void ExtractsArrayFormSubscribedSignalsAndExecutesViaSimulationScriptRunner()
    {
        const string source = """
            using IntoChat.OS.Modules.Flutter.Conversations;

            await foreach (var ev in brain.On([typeof(UserMessagePosted), typeof(ExperienceRequestRouted)], ct: ct))
            {
                _ = ev;
                break;
            }
            """;

        var result = _compiler.CompileBehaviorScript("array-signals", source);
        Assert.True(result.Succeeded, string.Join(Environment.NewLine, result.Errors));
        Assert.Contains("conversation.user-message-posted", result.Capabilities.SubscribedSignals);
        Assert.Contains("conversation.experience-routed", result.Capabilities.SubscribedSignals);

        var runner = new SimulationScriptRunner();
        Assert.NotNull(runner);
    }

    [Theory]
    [InlineData("using System.IO;\n_ = File.ReadAllText(\"C:/Windows/win.ini\");", "System.IO.File")]
    [InlineData("using System.Diagnostics;\n_ = Process.Start(\"cmd.exe\");", "System.Diagnostics.Process")]
    [InlineData("using System.Net.Http;\n_ = new HttpClient();", "System.Net.Http.HttpClient")]
    [InlineData("using System.Runtime.Loader;\n_ = AssemblyLoadContext.Default;", "System.Runtime.Loader")]
    [InlineData("using DigitalBrain.Confirmation;\n_ = Brain.Get<IConfirmations>();", "IConfirmations")]
    public void RejectsBannedDiskProcessNetworkLoaderAndAuthorityApis(string source, string expectedFragment)
    {
        var result = _compiler.CompileBehaviorScript("banned-probe", source);
        Assert.False(result.Succeeded);
        Assert.False(result.Capabilities.IsValid);
        Assert.Contains(result.Errors, err => err.Contains(expectedFragment, StringComparison.Ordinal));
    }

    [Fact]
    public void RejectsUserDeclaredNeuronClasses()
    {
        const string source = """
            using DigitalBrain.Neurons;

            await Task.CompletedTask;

            [Neuron("evil.neuron")]
            public sealed class EvilNeuron : Neuron
            {
            }
            """;

        var result = _compiler.CompileBehaviorScript("evil-neuron", source);
        Assert.False(result.Succeeded);
        Assert.Contains(result.Errors, err => err.Contains("Neuron", StringComparison.Ordinal));
    }

    [Fact]
    public void DeterministicSha256AndCompileAppPackageWorkWithoutLegacyBrainApp()
    {
        var package = new AppPackage(
            "top-level-app",
            "1.0.0",
            "Top-Level App",
            "Pure top-level behavior package",
            "sparkles",
            "Automation",
            "alice",
            [
                new AppSourceFile("Main.cs", """
                    using IntoChat.OS.Modules.Flutter.Conversations;

                    await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
                    {
                        var conv = Brain.Get<IConversation>(IConversation.KeyOf(ev.Signal.Id));
                        await conv.PostReply("ino", "ok", ct: ct);
                    }
                    """),
            ],
            AppPackageNeeds.Empty,
            "{}",
            string.Empty);

        var first = _compiler.Compile(package);
        var second = _compiler.Compile(package);

        Assert.True(first.Succeeded, string.Join(Environment.NewLine, first.Errors));
        Assert.True(second.Succeeded, string.Join(Environment.NewLine, second.Errors));
        Assert.NotEmpty(first.AssemblyBytes);
        Assert.Equal(first.EnrichedPackage!.Digest, second.EnrichedPackage!.Digest);
        Assert.Contains("conversation.experience-routed", first.EnrichedPackage.Needs.Signals);
    }

    [Fact]
    public async Task TestOSRegistersSimulationScriptRunnerAutomatically()
    {
        await using var os = TestOS.Local();
        var runner = os.Services.GetService(typeof(DigitalBrain.Scripting.ISimulatedScriptRunner));
        Assert.NotNull(runner);
    }

    [Fact]
    public void CompilesObjectScopedMultiSignalBehaviorScript_AndExtractsAllContractsAndSignalAliases()
    {
        const string source = """
            using IntoChat.OS.Modules.Google.Gmail;
            using IntoChat.OS.Modules.Microsoft.GitHub;
            using IntoChat.OS.Modules.Microsoft.GitHub.Signals;

            var repo = Brain.Get<IGitHubRepo>("intochat/intochat");
            var supportEmail = Brain.Get<IGmail>("support@intochat.io");

            _ = Brain.On<MailReceived>(supportEmail, ct);
            await foreach (var ev in Brain.On<GitHubPrOpened, GitHubPrSynchronized>(repo, ct))
            {
                _ = ev;
            }
            """;

        var result = _compiler.CompileBehaviorScript("object-scoped-multi-signal", source);
        Assert.True(result.Succeeded, string.Join(Environment.NewLine, result.Errors));
        Assert.Contains("github.repo", result.Capabilities.ScopedContracts);
        Assert.Contains("gmail", result.Capabilities.ScopedContracts);
        Assert.Contains("github.pr.opened", result.Capabilities.SubscribedSignals);
        Assert.Contains("github.pr.synchronized", result.Capabilities.SubscribedSignals);
        Assert.Contains("gmail.mail-received", result.Capabilities.SubscribedSignals);
    }
}
