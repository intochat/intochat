using DigitalBrain;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Kernel;
using IntoChat.OS.Kernel.Composition.Kernel;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;

namespace IntoChat.OS.Tests.Unit.Apps.Ino;

public sealed class InoFormerNamesFacts
{
    private static readonly IContractAssemblySource Assemblies = new ModuleInventory(OperatingSystemModules.Modules);

    [Fact]
    public void AFormerFullNameFindsTheRenamedContract() =>
        Assert.Equal(typeof(IFiles), LoadedContracts.Find("IntoChat.OS.Modules.Apps.IInoFiles", Assemblies));

    [Fact]
    public void AFormerWireAliasFindsTheRenamedContract() =>
        Assert.Equal(typeof(IFiles), KernelInvocationSink.ContractOf("ino.files"));

    [Fact]
    public async Task InoSeatsItsUpdatedContractsOnTheConversation()
    {
        var settings = new UserSettingsState() with { DisplayName = "Ada", DefaultModel = "qwen3.5:4b" };
        var currentDef = InoAgentDefinition.For(settings);
        RecordingConversation.Reset();

        await using var os = DigitalBrain.Testing.TestOS.Local();
        os.Register<RecordingConversation>();
        os.Register<InoMessengerStore>();

        var owner = new BrainId("owner");
        using var person = os.Edge.Enter(os.Edge.Module("ino-test", owner));
        var store = os.Get<IntoChat.OS.Apps.Ino.Contracts.IInoMessengerStore>(
            new NeuronId(owner, "ino.messenger", InoMessengerStore.DefaultKey));
        await store.SeatInoAsync("main", settings, settings.DefaultModel);

        Assert.Equal("ino", RecordingConversation.SeatedAgentId);
        Assert.NotNull(RecordingConversation.SeatedDefinition);
        Assert.Equal(currentDef.Contracts, RecordingConversation.SeatedDefinition!.Contracts);
    }

    [DigitalBrain.Neurons.Neuron(IConversation.Type)]
    private sealed class RecordingConversation : DigitalBrain.Neurons.Neuron, IConversation
    {
        public static string? SeatedAgentId { get; private set; }
        public static AgentDefinition? SeatedDefinition { get; private set; }

        public static void Reset()
        {
            SeatedAgentId = null;
            SeatedDefinition = null;
        }

        public Task Seat(string agentId, AgentDefinition definition)
        {
            SeatedAgentId = agentId;
            SeatedDefinition = definition;
            return Task.CompletedTask;
        }

        public Task Configure(ThreadTrustPosture posture, ThreadKind kind, string? title = null, string? leadAgentId = null) => Task.CompletedTask;
        public Task<string?> Say(string text, ModelId? model = null, AttachmentRef[]? attachments = null, string? messageId = null, EntryId? replyTo = null) => throw new NotSupportedException();
        public Task Stop() => Task.CompletedTask;
        public Task<string> Regenerate(EntryId reply) => throw new NotSupportedException();
        public Task Post(string text, string id, Visibility visibility = Visibility.Everyone) => Task.CompletedTask;
        public Task ReplyTurn(string runId, string text, string? agentId = null) => Task.CompletedTask;
        public Task Voiced(string heard, string reply, ModelId model, string id) => Task.CompletedTask;
        public Task<ConversationView> Read(long? sinceRevision = null) => Task.FromResult(new ConversationView(ConversationId.Parse("main"), 0, [], [], null, [], false, []));
        public Task Invite(AccountId friend, DigitalBrain.BrainId? friendBrain = null, DigitalBrain.Components.Role role = DigitalBrain.Components.Role.Editor) => throw new NotSupportedException();
        public Task Pin(string screenType, string screenKey = "default") => Task.CompletedTask;
        public Task<DigitalBrain.Units.PublishedView> Act(string screenType, string screenKey, DigitalBrain.UI.Command command) => throw new NotSupportedException();
        public Task Here() => Task.CompletedTask;
        public Task Leave() => Task.CompletedTask;
        public Task React(EntryId target, string emoji, bool remove = false) => Task.CompletedTask;
        public Task Edit(EntryId target, string text) => Task.CompletedTask;
        public Task Delete(EntryId target) => Task.CompletedTask;
    }
}
