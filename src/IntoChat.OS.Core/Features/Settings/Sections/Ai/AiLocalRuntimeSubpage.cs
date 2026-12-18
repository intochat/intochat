using System.Globalization;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Apps.Settings.Model;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;

/// <summary>Local runtime installs, Ollama/LM Studio server, and voice/call pipeline subpages for <see cref="AiSection"/>.</summary>
internal static class AiLocalRuntimeSubpage
{
    public static bool InstallsAllowed(ModelsBillingSettingsState state) => !state.IsCloudTopology;

    public static SettingsGroupModel VoiceRolesAndPersonaGroup(SettingsContext context) => SettingsFields.Group(
        "voice",
        "Voice & call pipeline",
        context,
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
        foreach (var deviceModel in deviceModels)
        {
            var sizeGiB = deviceModel.Card.Bytes is { } b && b > 0
                ? string.Create(CultureInfo.InvariantCulture, $" · {b / (1024d * 1024d * 1024d):0.##} GB")
                : string.Empty;
            rows.Add(new SettingsRowModel(
                $"models:catalog:{deviceModel.Card.Id.Value}",
                deviceModel.Card.Name,
                $"{deviceModel.Card.Id.Value} · {deviceModel.Runtime.Value}{sizeGiB} · Fit: {deviceModel.Fit}",
                Control: _ => StatusPill(InstallStatusKind(deviceModel.State), deviceModel.State.ToString())));
        }

        if (installQueue.Length > 0)
        {
            foreach (var install in installQueue)
            {
                var label = KnownModels.Find(install.Model.Value)?.Name ?? install.Model.Value;
                rows.Add(new SettingsRowModel(
                    $"models:install:{install.Model.Value}",
                    label,
                    install.Runtime.Value,
                    Control: _ => StatusPill(InstallStatusKind(install.State), FormatInstallStatus(install))));
            }
        }
        else if (deviceModels.Length == 0)
        {
            rows.Add(new SettingsRowModel("models:install:none", "No model installs in progress."));
        }

        rows.Add(new SettingsRowModel("models:install:form", "Install a local model",
            Below: _ => SettingsControls.InstallModelForm(state)));

        return new SettingsGroupModel("installs", "Local installs", rows);
    }

    public static SettingsPageModel LocalServerPage(SettingsContext context)
    {
        var state = context.App.Models;
        var heading = "Local Model Server · Ollama & LM Studio";
        IReadOnlyList<IReadOnlyList<string>> rows =
        [
            ["Server", "Ollama Local Server"],
            ["Endpoint", state.LocalOllamaEndpoint],
            ["Active local model", state.DefaultModel],
            ["Reasoning effort", "Medium · Local execution"],
        ];
        return new SettingsPageModel(
            "detail-local-server",
            heading,
            "Ollama Local Server · Zero-telemetry local inference endpoint.",
            [
                new SettingsGroupModel("details", "AI / local-server",
                [
                    new SettingsRowModel("details:table", heading,
                        Custom: new SettingsCustomField(_ => Table(heading, ["Property", "Value"], rows))),
                ]),
            ],
            BackLabel: "Back to AI",
            Back: _ => Sends(new SettingsGoBack()));
    }

    private static ChoiceField VoiceField(ModelsBillingSettingsState state) => new(
        "models:voice",
        "Ino's voice",
        "Used in calls and read-aloud.",
        SettingsControls.VoicePersona,
        SettingsControls.ResolveVoicePersona(state),
        VoiceOptions(state),
        Managed: SettingsRules.IsManaged(state.Variables, SettingsControls.VoicePersona));

    private static ComboBoxOption[] VoiceOptions(ModelsBillingSettingsState state) => state.IsCloudTopology
        ?
        [
            new ComboBoxOption("default", "Default"),
            new ComboBoxOption("marin", "Marin (OpenAI / Foundry)"),
            new ComboBoxOption("cedar", "Cedar (OpenAI / Foundry)"),
            new ComboBoxOption("coral", "Coral (OpenAI / Foundry)"),
            new ComboBoxOption("sage", "Sage (OpenAI / Foundry)"),
            new ComboBoxOption("alloy", "Alloy (OpenAI / Foundry)"),
            new ComboBoxOption("verse", "Verse (OpenAI / Foundry)"),
            new ComboBoxOption("Kore", "Kore (Gemini)"),
            new ComboBoxOption("Puck", "Puck (Gemini)"),
            new ComboBoxOption("Aoede", "Aoede (Gemini)"),
            new ComboBoxOption("Charon", "Charon (Gemini)"),
            new ComboBoxOption("Fenrir", "Fenrir (Gemini)"),
        ]
        :
        [
            new ComboBoxOption("default", "Default"),
            new ComboBoxOption("Heart", "Heart (Local Kokoro · Warm EN)"),
            new ComboBoxOption("Bella", "Bella (Local Kokoro · EN)"),
            new ComboBoxOption("Emma", "Emma (Local Kokoro · British EN)"),
            new ComboBoxOption("George", "George (Local Kokoro · British EN)"),
            new ComboBoxOption("F1", "F1 (Local Supertonic 3 · EN/UK/RU)"),
            new ComboBoxOption("F2", "F2 (Local Supertonic 3 · EN/UK/RU)"),
            new ComboBoxOption("M1", "M1 (Local Supertonic 3 · EN/UK/RU)"),
            new ComboBoxOption("M2", "M2 (Local Supertonic 3 · EN/UK/RU)"),
            new ComboBoxOption("marin", "Marin (OpenAI)"),
            new ComboBoxOption("cedar", "Cedar (OpenAI)"),
            new ComboBoxOption("coral", "Coral (OpenAI)"),
            new ComboBoxOption("sage", "Sage (OpenAI)"),
            new ComboBoxOption("alloy", "Alloy (OpenAI)"),
            new ComboBoxOption("verse", "Verse (OpenAI)"),
            new ComboBoxOption("Kore", "Kore (Gemini)"),
            new ComboBoxOption("Puck", "Puck (Gemini)"),
            new ComboBoxOption("Aoede", "Aoede (Gemini)"),
            new ComboBoxOption("Charon", "Charon (Gemini)"),
            new ComboBoxOption("Fenrir", "Fenrir (Gemini)"),
        ];

    private static string FormatInstallStatus(Install install)
    {
        var pct = (int)Math.Floor(Math.Clamp(install.Percent, 0d, 100d));
        return install.State switch
        {
            InstallState.Queued => "Queued",
            InstallState.Downloading => string.Create(CultureInfo.InvariantCulture, $"Downloading {pct}%"),
            InstallState.Verifying => "Verifying",
            InstallState.Ready => "Ready",
            InstallState.Loaded => "Loaded",
            InstallState.Failed => string.IsNullOrWhiteSpace(install.Error) ? "Failed" : $"Failed · {install.Error}",
            InstallState.Cancelled => "Cancelled",
            _ => install.State.ToString(),
        };
    }

    private static StatusKind InstallStatusKind(InstallState state) => state switch
    {
        InstallState.Ready or InstallState.Loaded => StatusKind.Done,
        InstallState.Queued or InstallState.Downloading or InstallState.Verifying => StatusKind.Working,
        InstallState.Failed => StatusKind.Error,
        _ => StatusKind.Idle,
    };
}
