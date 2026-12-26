using IntoChat.Software.Settings.Internal.Settings.Contracts;
using IntoChat.Software.Settings.Internal.Settings.Rendering;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.AI.Devices;
using System.Globalization;
using IntoChat.Software.Settings.Internal.Settings.Fields;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Cloud.Devices;
using IntoChat.Sdk.Cloud.Devices.Enrollment;
using IntoChat.Sdk.Cloud.Devices.Routing;
using static IntoChat.Sdk.UI.Kit.Kit;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Ai;

internal static class AiLocalRuntimeSubpage
{
    private static readonly ModelCard[] CuratedCatalogCards =
    [
        KnownModels.MuseGlimmer15,
        KnownModels.Qwen25Coder14B,
        KnownModels.MiniCpm515BA25BUncensored,
        KnownModels.Qwen35,
        KnownModels.WhisperLargeV3Turbo,
        KnownModels.Kokoro82M,
        KnownModels.Supertonic3,
        KnownModels.EmbeddingGemma,
    ];

    public static bool InstallsAllowed(ModelsBillingSettingsState state) => !state.IsCloudTopology;

    public static SettingsGroupModel VoiceRolesAndPersonaGroup(SettingsContext context) => SettingsFields.Group(
        "voice", "Voice & call pipeline", context,
        [
            VoiceField(context.App.Models),
            AiSection.RoleField(context, ModelRole.Hear, "Captioning & speech-to-text (Hear)", "Transcribes every speaker in 1:1 and group calls into live captions and call memory."),
            AiSection.RoleField(context, ModelRole.Speak, "Spoken replies (Speak)", "Synthesizes Ino's voice in group calls, local setups, and DGX Spark."),
            AiSection.RoleField(context, ModelRole.Talk, "1:1 native speech-to-speech (Talk Â· optional)", "Direct voice-to-voice model for 1:1 owner calls; leave unset to use Hear + Conversation + Speak."),
        ],
        description: "Group calls and local/DGX nodes use Hear + Conversation + Speak so Ino keeps all tools, rules, and memory.");

    public static SettingsGroupModel InstallsGroup(ModelsBillingSettingsState state)
    {
        var hw = state.Device?.Hardware ?? new Hardware(0L, 0L, []);
        var deviceModels = state.Device?.Models ?? [];
        var queueById = BuildQueueIndex(state.Device?.Queue ?? []);
        var deviceById = BuildDeviceModelIndex(deviceModels);
        var rows = new List<SettingsRowModel>(CuratedCatalogCards.Length + deviceModels.Length + 4)
        {
            new("models:hardware:banner", "Hardware probe", Custom: new SettingsCustomField(_ => SettingsControls.HardwareReadinessBanner(hw))),
        };

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var card in CuratedCatalogCards)
        {
            seen.Add(card.Id.Value);
            deviceById.TryGetValue(card.Id.Value, out var dm);
            queueById.TryGetValue(card.Id.Value, out var activeInstall);
            rows.Add(BuildCatalogCardRow(card, dm, activeInstall, hw));
        }

        AppendRemainingDeviceRows(deviceModels, queueById, seen, hw, rows);
        rows.Add(SettingsControls.CustomModelDrawerRow(state));
        return new SettingsGroupModel("installs", "Models & Downloads", rows);
    }

    public static SettingsPageModel LocalServerPage(SettingsContext context)
    {
        var state = context.App.Models;
        const string heading = "Local Model Server Â· Ollama & LM Studio";
        IReadOnlyList<IReadOnlyList<string>> rows =
        [
            ["Server", "Ollama Local Server"], ["Endpoint", state.LocalOllamaEndpoint],
            ["Active local model", state.DefaultModel], ["Reasoning effort", "Medium Â· Local execution"],
        ];
        return new SettingsPageModel("detail-local-server", heading, "Ollama Local Server Â· Zero-telemetry local inference endpoint.",
            [new SettingsGroupModel("details", "AI / local-server", [new("details:table", heading, Custom: new SettingsCustomField(_ => new DataTable(heading, ["Property", "Value"], rows)))])],
            BackLabel: "Back to AI", Back: _ => Sends(new SettingsGoBack()));
    }

    private static SettingsRowModel BuildCatalogCardRow(ModelCard card, DeviceModel? dm, Install? activeInstall, Hardware hw)
    {
        var fit = HardwareReadinessTierEvaluator.EvaluateModelFit(card, hw);
        var installState = activeInstall?.State ?? dm?.State ?? InstallState.Available;
        var detail = SettingsControls.FormatCatalogCardDetail(card, hw, fit, activeInstall);
        var (fitKind, fitLabel) = SettingsControls.FitBadge(fit);
        var statusLabel = activeInstall is not null ? FormatInstallStatus(activeInstall) : installState.ToString();

        return new SettingsRowModel(
            $"models:catalog:{card.Id.Value}",
            card.Name,
            detail,
            Control: _ => HStack(Space.Xs, StatusPill(fitKind, fitLabel), StatusPill(InstallStatusKind(installState), statusLabel))) { Below = _ => BuildCatalogCardBelow(card, fit, installState, activeInstall) };
    }

    private static Node BuildCatalogCardBelow(ModelCard card, Fit fit, InstallState installState, Install? activeInstall)
    {
        var actions = SettingsControls.ModelCatalogCardActions(card, fit, installState);
        if (activeInstall is null || installState is not (InstallState.Downloading or InstallState.Paused or InstallState.Verifying or InstallState.Queued))
        {
            return actions;
        }

        var ratio = Math.Clamp(activeInstall.Percent / 100d, 0d, 1d);
        return VStack(Space.Xs, new Progress(card.Name, ratio, FormatInstallStatus(activeInstall)), actions);
    }

    private static void AppendRemainingDeviceRows(
        DeviceModel[] deviceModels,
        Dictionary<string, Install> queueById,
        HashSet<string> seen,
        Hardware hw,
        List<SettingsRowModel> rows)
    {
        foreach (var dm in deviceModels)
        {
            if (!seen.Add(dm.Card.Id.Value)) { continue; }
            queueById.TryGetValue(dm.Card.Id.Value, out var activeInstall);
            rows.Add(BuildCatalogCardRow(dm.Card, dm, activeInstall, hw));
        }

        foreach (var (modelId, install) in queueById)
        {
            if (!seen.Add(modelId)) { continue; }
            var card = KnownModels.Find(modelId) ?? new ModelCard(install.Model, AiProvider.Ollama, install.Runtime.Value, modelId, Where.Device, Abilities.Text, Tier.Balanced, Bytes: install.TotalBytes > 0 ? install.TotalBytes : null);
            rows.Add(BuildCatalogCardRow(card, null, install, hw));
        }
    }

    private static Dictionary<string, Install> BuildQueueIndex(Install[] queue)
    {
        var map = new Dictionary<string, Install>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in queue) { map.TryAdd(entry.Model.Value, entry); }
        return map;
    }

    private static Dictionary<string, DeviceModel> BuildDeviceModelIndex(DeviceModel[] models)
    {
        var map = new Dictionary<string, DeviceModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var dm in models) { map.TryAdd(dm.Card.Id.Value, dm); }
        return map;
    }

    private static ChoiceField VoiceField(ModelsBillingSettingsState state) => new(
        "models:voice", "Ino's voice", "Used in calls and read-aloud.",
        SettingsControls.VoicePersona, SettingsControls.ResolveVoicePersona(state), VoiceOptions(state),
        Managed: SettingsRules.IsManaged(state.Variables, SettingsControls.VoicePersona));

    private static ComboBoxOption[] VoiceOptions(ModelsBillingSettingsState state)
    {
        ComboBoxOption[] cloud =
        [
            new("default", "Default"), new("marin", "Marin (OpenAI / Foundry)"), new("cedar", "Cedar (OpenAI / Foundry)"),
            new("coral", "Coral (OpenAI / Foundry)"), new("sage", "Sage (OpenAI / Foundry)"), new("alloy", "Alloy (OpenAI / Foundry)"),
            new("verse", "Verse (OpenAI / Foundry)"), new("Kore", "Kore (Gemini)"), new("Puck", "Puck (Gemini)"),
            new("Aoede", "Aoede (Gemini)"), new("Charon", "Charon (Gemini)"), new("Fenrir", "Fenrir (Gemini)"),
        ];
        if (state.IsCloudTopology) { return cloud; }
        return
        [
            new("default", "Default"), new("Heart", "Heart (Local Kokoro Â· Warm EN)"), new("Bella", "Bella (Local Kokoro Â· EN)"),
            new("Emma", "Emma (Local Kokoro Â· British EN)"), new("George", "George (Local Kokoro Â· British EN)"),
            new("F1", "F1 (Local Supertonic 3 Â· EN/UK/RU)"), new("F2", "F2 (Local Supertonic 3 Â· EN/UK/RU)"),
            new("M1", "M1 (Local Supertonic 3 Â· EN/UK/RU)"), new("M2", "M2 (Local Supertonic 3 Â· EN/UK/RU)"),
            .. cloud.Skip(1).Select(static o => o.Label.Contains("OpenAI / Foundry", StringComparison.Ordinal) ? new ComboBoxOption(o.Id, o.Label.Replace("OpenAI / Foundry", "OpenAI", StringComparison.Ordinal)) : o),
        ];
    }

    private static string FormatInstallStatus(Install install) => install.State switch
    {
        InstallState.Queued => "Queued",
        InstallState.Downloading => string.Create(CultureInfo.InvariantCulture, $"Downloading {(int)Math.Floor(Math.Clamp(install.Percent, 0d, 100d))}%"),
        InstallState.Paused => string.Create(CultureInfo.InvariantCulture, $"Paused {(int)Math.Floor(Math.Clamp(install.Percent, 0d, 100d))}%"),
        InstallState.Verifying => "Verifying",
        InstallState.Ready => "Ready",
        InstallState.Loaded => "Loaded",
        InstallState.Failed => string.IsNullOrWhiteSpace(install.Error) ? "Failed" : $"Failed Â· {install.Error}",
        InstallState.Cancelled => "Cancelled",
        _ => install.State.ToString(),
    };

    private static StatusKind InstallStatusKind(InstallState state) => state switch
    {
        InstallState.Ready or InstallState.Loaded => StatusKind.Done,
        InstallState.Queued or InstallState.Downloading or InstallState.Verifying => StatusKind.Working,
        InstallState.Paused => StatusKind.NeedsYou,
        InstallState.Failed => StatusKind.Error,
        _ => StatusKind.Idle,
    };
}
