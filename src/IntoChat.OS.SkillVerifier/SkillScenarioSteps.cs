using System.Globalization;
using DigitalBrain;
using DigitalBrain.Testing.Bdd;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.SkillVerifier;

internal static class SkillScenarioSteps
{
    private static readonly BrainId OwnerBrain = new("owner");

    public static InMemoryFeatureRunner BuildRunner(
        string scriptId,
        string csharpSource,
        BehaviorCapabilities capabilities,
        ILogger? logger,
        IRoslynSandboxBridge? roslynBridge)
    {
        var runner = new InMemoryFeatureRunner()
            .ConfigureTestOS(options =>
            {
                options.DefaultBrain = OwnerBrain;
                options.Services = SkillScenarioServices.Build(roslynBridge);
            });

        RegisterConversationSteps(runner, scriptId, csharpSource);
        SkillScenarioAssertions.Register(runner, scriptId, csharpSource, capabilities);
        CreatorTwinScenarioBindings.RegisterDomainTwinSteps(runner, scriptId, csharpSource, logger);
        return runner;
    }

    private static void RegisterConversationSteps(InMemoryFeatureRunner runner, string scriptId, string csharpSource)
    {
        var messageSequence = 0;
        runner.RegisterGiven(
            @"Default Ino behaviors are active",
            (ctx, _, token) => EnsureBehaviorsMountedAsync(ctx, scriptId, csharpSource, includeCompanionDefaults: true, token));

        runner.RegisterWhen(
            @"user posts ""(.*)"" in conversation ""(.*)""",
            (ctx, args, token) => PostUserMessageAsync(ctx, scriptId, csharpSource, args, Interlocked.Increment(ref messageSequence), token));

        runner.RegisterWhen(
            @"DirectAssistantReplyRequested is published for ""(.*)"" in conversation ""(.*)""",
            (ctx, args, token) => PublishDirectReplyRequestAsync(ctx, scriptId, csharpSource, args, Interlocked.Increment(ref messageSequence), token));

        runner.RegisterWhen(
            @"AssistantReplyPosted is published with ""(.*)"" in conversation ""(.*)""",
            (ctx, args, token) => PublishAssistantReplyAsync(ctx, scriptId, csharpSource, args, Interlocked.Increment(ref messageSequence), token));
    }

    private static async Task PostUserMessageAsync(
        TestOsBddContext ctx,
        string scriptId,
        string csharpSource,
        IReadOnlyList<string> args,
        int seq,
        CancellationToken token)
    {
        var convKey = NormalizeConversationKey(args[1]);
        await EnsureBehaviorsMountedAsync(ctx, scriptId, csharpSource, includeCompanionDefaults: false, token).ConfigureAwait(false);
        using (EnterOwner(ctx))
        {
            var id = string.Create(CultureInfo.InvariantCulture, $"creator-bdd-{seq}");
            _ = await ctx.Brain.Get<IConversation>(convKey).PostUserMessage(args[0], clientMessageId: id, ct: token).ConfigureAwait(false);
        }

        await ctx.IdleAsync().ConfigureAwait(false);
    }

    private static async Task PublishDirectReplyRequestAsync(
        TestOsBddContext ctx,
        string scriptId,
        string csharpSource,
        IReadOnlyList<string> args,
        int seq,
        CancellationToken token)
    {
        var convId = ParseConversationId(args[1]);
        await EnsureBehaviorsMountedAsync(ctx, scriptId, csharpSource, includeCompanionDefaults: false, token).ConfigureAwait(false);
        using (EnterOwner(ctx))
        {
            var reqId = EntryIds.Post(string.Create(CultureInfo.InvariantCulture, $"req-{seq}"));
            await ctx.Brain.Publish(new DirectAssistantReplyRequested(convId, reqId, args[0], "You are Ino, the helpful assistant in IntoChat.", ConversationKey: IConversation.KeyOf(convId)), token).ConfigureAwait(false);
        }

        await ctx.IdleAsync().ConfigureAwait(false);
    }

    private static async Task PublishAssistantReplyAsync(
        TestOsBddContext ctx,
        string scriptId,
        string csharpSource,
        IReadOnlyList<string> args,
        int seq,
        CancellationToken token)
    {
        var convId = ParseConversationId(args[1]);
        await EnsureBehaviorsMountedAsync(ctx, scriptId, csharpSource, includeCompanionDefaults: false, token).ConfigureAwait(false);
        using (EnterOwner(ctx))
        {
            var entryId = EntryIds.Reply(string.Create(CultureInfo.InvariantCulture, $"run-{seq}"));
            await ctx.Brain.Publish(new AssistantReplyPosted(convId, entryId, $"reply-{seq}", "ino", args[0], 1L), token).ConfigureAwait(false);
        }

        await ctx.IdleAsync().ConfigureAwait(false);
    }

    internal static async Task EnsureBehaviorsMountedAsync(
        TestOsBddContext ctx,
        string scriptId,
        string csharpSource,
        bool includeCompanionDefaults,
        CancellationToken ct)
    {
        var box = ctx.Os.Services.GetRequiredService<SkillScenarioServices.ScenarioOsBox>();
        ctx.EnsureInitialized("creator-behavior-os", os =>
        {
            box.Os = os;
            os.Register(typeof(AIModule).Assembly, [typeof(AIModule)]);
            os.Register(typeof(AppsModule).Assembly, [typeof(AppsModule)]);
            os.Register(typeof(RoslynModule).Assembly, [typeof(RoslynModule)]);
            ctx.TrackDisposable(os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain)));
        });

        using (EnterOwner(ctx))
        {
            var host = ctx.Brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey);
            await MountUnderTestAsync(ctx, host, scriptId, csharpSource, ct).ConfigureAwait(false);
            if (includeCompanionDefaults)
            {
                await MountCompanionsAsync(ctx, host, scriptId, ct).ConfigureAwait(false);
            }
        }
    }

    private static async Task MountUnderTestAsync(TestOsBddContext ctx, IBehaviorHost host, string scriptId, string csharpSource, CancellationToken ct)
    {
        if (!ctx.Items.ContainsKey("under-test-mounted"))
        {
            ctx.Items["under-test-mounted"] = true;
            await MountStrictAsync(host, scriptId, csharpSource, ct).ConfigureAwait(false);
        }
    }

    private static async Task MountCompanionsAsync(TestOsBddContext ctx, IBehaviorHost host, string scriptId, CancellationToken ct)
    {
        if (ctx.Items.ContainsKey("companion-defaults-mounted"))
        {
            return;
        }

        ctx.Items["companion-defaults-mounted"] = true;
        if (!string.Equals(CreatorBehaviorCatalog.DefaultRouterId, scriptId, StringComparison.Ordinal))
        {
            await MountStrictAsync(host, CreatorBehaviorCatalog.DefaultRouterId, InoBehaviorScripts.ReadSource(InoBehaviorScripts.RouterScript), ct).ConfigureAwait(false);
        }
    }

    private static async Task MountStrictAsync(IBehaviorHost host, string scriptId, string source, CancellationToken ct)
    {
        var sha = CreatorBehaviorCatalog.ComputeSha256(source);
        var result = await host.Mount(scriptId, source, sha, ct: ct).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            throw new BddAssertionException($"Failed to mount behavior '{scriptId}': {string.Join("; ", result.Errors)}");
        }
    }

    internal static IDisposable EnterOwner(TestOsBddContext ctx)
        => ctx.Os.Edge.Enter(ctx.Os.Edge.Person("owner", "owner", OwnerBrain));

    private static ConversationId ParseConversationId(string raw)
    {
        var trimmed = raw.Trim();
        const string prefix = "conversations/";
        if (trimmed.StartsWith(prefix, StringComparison.Ordinal))
        {
            trimmed = trimmed[prefix.Length..];
        }

        return ConversationId.Parse(trimmed);
    }

    internal static string NormalizeConversationKey(string conversationKey)
    {
        var trimmed = conversationKey.Trim();
        return trimmed.StartsWith("conversations/", StringComparison.Ordinal)
            ? trimmed
            : IConversation.KeyOf(ConversationId.Parse(trimmed));
    }
}
