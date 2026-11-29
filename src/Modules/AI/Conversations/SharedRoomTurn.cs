using System.Text.Json;
using System.Text.Json.Nodes;
using DigitalBrain;
using DigitalBrain.Log;
using DigitalBrain.UI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Conversations;

// What a shared room's agent sees and may call. Its transcript is the room's recent visible messages with each human
// speaker attributed; its tools are the room-safe ones and nothing else, and they act only on this room's pinned screens.
internal static class SharedRoomTurn
{
    public const int MaxModelCalls = 4;
    public const string RefusedCode = "room_tool_refused";

    public static AiMessage[] Transcript(Said[] messages)
    {
        var transcript = new AiMessage[messages.Length];
        for (var i = 0; i < messages.Length; i++)
        {
            var message = messages[i];
            var sender = message.Sender ?? DefaultSender(message);
            var agent = sender.Kind == SenderKind.Agent;
            transcript[i] = new AiMessage(agent ? "assistant" : "user", [new AiText(agent ? message.Text : Attributed(sender, message.Text))]) { Sender = sender };
        }
        return transcript;
    }

    // The pinned screens are read once, when the turn is planned; a screen pinned later is the next turn's.
    public static IReadOnlyList<AIFunction> Tools(
        BrainId brain,
        PinnedScreen[] pinned,
        Func<string, Type> requirePinnableScreen,
        Func<NeuronId, IScreen> screenOf,
        ILogger logger)
    {
        if (pinned.Length == 0)
        {
            return [];
        }

        return
        [
            new RoomTool(
                SharedRoomAgentPolicy.RoomListPinnedAppsToolName,
                "Lists the [Shareable] mini-apps currently pinned in this shared room.",
                """{"type":"object","properties":{},"additionalProperties":false}""",
                (_, _) => Task.FromResult(ListPinned(pinned))),
            new RoomTool(
                SharedRoomAgentPolicy.RoomActToolName,
                "Dispatches a room-safe command onto a pinned [Shareable] mini-app in this room (e.g. room.checklist add/toggle).",
                """{"type":"object","properties":{"screenType":{"type":"string"},"screenKey":{"type":"string"},"target":{"type":"string"},"signal":{"type":"string"},"args":{"type":"object"}},"required":["screenType","signal"],"additionalProperties":false}""",
                (arguments, ct) => Act(brain, pinned, requirePinnableScreen, screenOf, logger, arguments, ct)),
        ];
    }

    private static string ListPinned(PinnedScreen[] pinned)
    {
        var array = new JsonArray();
        foreach (var screen in pinned)
        {
            array.Add(new JsonObject { ["screenType"] = screen.ScreenType, ["screenKey"] = screen.ScreenKey });
        }
        return new JsonObject { ["pinnedApps"] = array }.ToJsonString();
    }

    private static async Task<string> Act(
        BrainId brain,
        PinnedScreen[] pinned,
        Func<string, Type> requirePinnableScreen,
        Func<NeuronId, IScreen> screenOf,
        ILogger logger,
        string argumentsJson,
        CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(argumentsJson) ? "{}" : argumentsJson);
            var root = doc.RootElement;
            var screenType = Text(root, "screenType");
            var screenKey = Text(root, "screenKey") ?? "default";
            var target = Text(root, "target") ?? ".";
            var signal = Text(root, "signal");
            JsonElement? args = root.TryGetProperty("args", out var ar) && ar.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
                ? ar.Clone()
                : null;

            if (string.IsNullOrWhiteSpace(screenType) || string.IsNullOrWhiteSpace(signal))
            {
                return Refused("room_act requires non-empty screenType and signal.");
            }

            if (!pinned.Any(p => string.Equals(p.ScreenType, screenType, StringComparison.Ordinal) && string.Equals(p.ScreenKey, screenKey, StringComparison.Ordinal)))
            {
                return Refused($"Screen '{screenType}/{screenKey}' is not pinned in this room.");
            }

            // Fail-closed: the host-private denylist, [Shareable], category, and an explicit [RoomSafe] (non-[PersonOnly]) signal are checked before dispatch.
            SharedRoomAgentPolicy.ValidateRoomSafeScreenSignal(requirePinnableScreen(screenType), signal);

            var screen = screenOf(new NeuronId(brain, screenType, screenKey));
            await screen.Dispatch(new Command(target, signal, args)).WaitAsync(ct);
            var view = await screen.Read().WaitAsync(ct);

            return new JsonObject
            {
                ["ok"] = true,
                ["screenType"] = screenType,
                ["screenKey"] = screenKey,
                ["signal"] = signal,
                ["generation"] = view?.Generation ?? 0L,
            }.ToJsonString();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogSwallowed(error, "room_act tool execution failed");
            return Refused(error.Message);
        }
    }

    private static string? Text(JsonElement root, string name)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!.Trim()
            : null;

    private static string Refused(string message) => TurnRunner.SerializeToolError(RefusedCode, message);

    private static SenderIdentity DefaultSender(Said said)
        => said.By switch
        {
            Participant.Human human => new SenderIdentity(human.Account.Value, human.Account.Value, SenderKind.Human),
            Participant.Assistant assistant => new SenderIdentity(assistant.AgentId, assistant.AgentId, SenderKind.Agent),
            _ => new SenderIdentity("unknown", "Unknown", SenderKind.Human),
        };

    // "[name (id)]: text", with continuation lines indented so a message cannot forge another speaker's line.
    private static string Attributed(SenderIdentity sender, string text)
    {
        var framedBody = text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal)
            .Replace("\n", "\n  ", StringComparison.Ordinal);
        return $"[{SpeakerToken(sender.DisplayName)} ({SpeakerToken(sender.AccountId)})]: {framedBody}";
    }

    private static string SpeakerToken(string value)
        => value.Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Replace("[", "", StringComparison.Ordinal)
            .Replace("]", "", StringComparison.Ordinal)
            .Trim();

    private sealed class RoomTool(string name, string description, string schema, Func<string, CancellationToken, Task<string>> invoke) : AIFunction
    {
        private readonly JsonElement _schema = JsonDocument.Parse(schema).RootElement.Clone();

        public override string Name => name;
        public override string Description => description;
        public override JsonElement JsonSchema => _schema;

        protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
        {
            var payload = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var entry in arguments) { payload[entry.Key] = entry.Value; }
            var result = await invoke(ToolJson.Serialize(payload), cancellationToken);
            using var parsed = JsonDocument.Parse(result);
            return parsed.RootElement.Clone();
        }
    }
}
