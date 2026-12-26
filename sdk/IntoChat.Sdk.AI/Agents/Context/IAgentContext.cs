using Orleans.Concurrency;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.AI.Agents.Context
{
    [NeuronAlias("agent-context"), DefaultNeuronType("agent-context")]
    public interface IAgentContext
    {
        Task Set(ContextEntry entry);
        Task Remove(string name);
        Task<bool> Upsert(ContextEntry entry);
        Task<bool> Withdraw(string name);
        [ReadOnly, AlwaysInterleave] Task<ContextSnapshot> Read();
    }

    public sealed record EntryProvenance(string Writer, DateTimeOffset At, string Trust);
    public sealed record ContextEntry(string Name, string Text, string[] Contracts, string[]? Tags = null, EntryProvenance? Provenance = null)
    {
        public string[] EffectiveTags => Tags ?? [];
    }
    public sealed record ContextSnapshot(long Revision, ContextEntry[] Entries);

    public static class ContextTags { public const string Inference = "inference", Interrupt = "interrupt", UiFocus = "ui.focus"; }

    public static class ContextTrust
    {
        public const string User = "user", App = "app", Model = "model", Platform = "platform";
        public static string Of(Caller? caller) => caller?.Actor switch
        {
            Actor.Person => User,
            Actor.Agent => Model,
            Actor.Kernel or Actor.Scheduler or Actor.Module => Platform,
            _ => App,
        };
    }

    public static class ContextKeys { public static string Of(string brain, string name) => $"{brain}/context/{name}"; }

    public static class SecurityPosture
    {
        public const string Key = "context/security.posture";
        public const string StopEntry = "stop", CancelFlowsTag = "cancel-flows";
        public const string StopText = "Stopped from Settings.";
        public static bool IsOwnerStop(ContextEntry? entry)
            => entry is { Name: StopEntry } && entry.EffectiveTags.Contains(ContextTags.Interrupt) && entry.Provenance?.Trust == ContextTrust.User;
        public static readonly string[] OwnerSurfaces = ["app.settings", "chat.shelf"];
    }
}

namespace IntoChat.AI.Agents.Context.Signals
{
    [Signal("agent-context.updated")] public sealed record ContextUpdated(string ContextId, long Revision, string Name, bool Ignored = false) : Signal;
    [Signal("agent-context.removed")] public sealed record ContextRemoved(string ContextId, long Revision, string Name) : Signal;
}
