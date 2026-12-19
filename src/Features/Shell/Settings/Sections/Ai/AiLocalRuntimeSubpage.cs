using System.Globalization;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Apps.Settings.Model;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;

internal static class AiLocalRuntimeSubpage
{
    public static bool InstallsAllowed(ModelsBillingSettingsState state) => !state.IsCloudTopology;

    public static SettingsGroupModel VoiceRolesAndPersonaGroup(SettingsContext context) => SettingsFields.Group(
        "voice", "Voice & call pipeline", context,
        [
            VoiceField(context.App.Models),
            AiSection.RoleField(context, ModelRole.Hear, "Captioning & speech-to-text (Hear)", "Transcribes every speaker in 1:1 and group calls into live captions and call memory."),
            AiSection.RoleField(context, ModelRole.Speak, "Spoken replies (Speak)", "Synthesizes Ino's voice in group calls, local setups, and DGX Spark."),
            AiSection.RoleField(context, ModelRole.Talk, "1:1 native speech-to-speech (Talk · optional)", "Direct voice-to-voice model for 1:1 owner calls; leave unset to use Hear + Conversation + Speak."),
        ],
        description: "Group calls and local/DGX nodes use Hear + Conversation + Speak so Ino keeps all tools, rules, and memory.");

    public static SettingsGroupModel InstallsGroup(ModelsBillingSettingsState state)
    {
        var deviceModels = state.Device?.Models ?? [];
        var installQueue = state.Device?.Queue ?? [];
        var rows = new List<SettingsRowModel>(deviceModels.Length + installQueue.Length + 2);
        foreach (var dm in deviceModels)
        {
            var sizeGiB = dm.Card.Bytes is { } b && b > 0 ? string.Create(CultureInfo.InvariantCulture, $" · {b / (1024d * 1024d * 1024d):0.##} GB") : string.Empty;
            rows.Add(new SettingsRowModel($"models:catalog:{dm.Card.Id.Value}", dm.Card.Name,
                $"{dm.Card.Id.Value} · {dm.Runtime.Value}{sizeGiB} · Fit: {dm.Fit}", Control: _ => StatusPill(InstallStatusKind(dm.State), dm.State.ToString())));
        }

        if (installQueue.Length > 0)
        {
            foreach (var install in installQueue)
            {
                rows.Add(new SettingsRowModel($"models:install:{install.Model.Value}", KnownModels.Find(install.Model.Value)?.Name ?? install.Model.Value,
                    install.Runtime.Value, Control: _ => StatusPill(InstallStatusKind(install.State), FormatInstallStatus(install))));
            }
        }
        else if (deviceModels.Length == 0)
        {
            rows.Add(new SettingsRowModel("models:install:none", "No model installs in progress."));
        }

        rows.Add(new SettingsRowModel("models:install:form", "Install a local model", Below: _ => SettingsControls.InstallModelForm(state)));
        return new SettingsGroupModel("installs", "Local installs", rows);
    }

    public static SettingsPageModel LocalServerPage(SettingsContext context)
    {
        var state = context.App.Models;
        const string heading = "Local Model Server · Ollama & LM Studio";
        IReadOnlyList<IReadOnlyList<string>> rows =
        [
            ["Server", "Ollama Local Server"], ["Endpoint", state.LocalOllamaEndpoint],
            ["Active local model", state.DefaultModel], ["Reasoning effort", "Medium · Local execution"],
        ];
        return new SettingsPageModel("detail-local-server", heading, "Ollama Local Server · Zero-telemetry local inference endpoint.",
            [new SettingsGroupModel("details", "AI / local-server", [new("details:table", heading, Custom: new SettingsCustomField(_ => Table(heading, ["Property", "Value"], rows)))])],
            BackLabel: "Back to AI", Back: _ => Sends(new SettingsGoBack()));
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
            new("default", "Default"), new("Heart", "Heart (Local Kokoro · Warm EN)"), new("Bella", "Bella (Local Kokoro · EN)"),
            new("Emma", "Emma (Local Kokoro · British EN)"), new("George", "George (Local Kokoro · British EN)"),
            new("F1", "F1 (Local Supertonic 3 · EN/UK/RU)"), new("F2", "F2 (Local Supertonic 3 · EN/UK/RU)"),
            new("M1", "M1 (Local Supertonic 3 · EN/UK/RU)"), new("M2", "M2 (Local Supertonic 3 · EN/UK/RU)"),
            .. cloud.Skip(1).Select(static o => o.Label.Contains("OpenAI / Foundry", StringComparison.Ordinal) ? new ComboBoxOption(o.Id, o.Label.Replace("OpenAI / Foundry", "OpenAI", StringComparison.Ordinal)) : o),
        ];
    }

    private static string FormatInstallStatus(Install install) => install.State switch
    {
        InstallState.Queued => "Queued",
        InstallState.Downloading => string.Create(CultureInfo.InvariantCulture, $"Downloading {(int)Math.Floor(Math.Clamp(install.Percent, 0d, 100d))}%"),
        InstallState.Verifying => "Verifying",
        InstallState.Ready => "Ready",
        InstallState.Loaded => "Loaded",
        InstallState.Failed => string.IsNullOrWhiteSpace(install.Error) ? "Failed" : $"Failed · {install.Error}",
        InstallState.Cancelled => "Cancelled",
        _ => install.State.ToString(),
    };

    private static StatusKind InstallStatusKind(InstallState state) => state switch
    {
        InstallState.Ready or InstallState.Loaded => StatusKind.Done,
        InstallState.Queued or InstallState.Downloading or InstallState.Verifying => StatusKind.Working,
        InstallState.Failed => StatusKind.Error,
        _ => StatusKind.Idle,
    };
}
