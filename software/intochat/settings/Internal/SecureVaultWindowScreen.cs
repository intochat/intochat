using IntoChat.Sdk.AI;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Secrets;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Settings.Contracts;
using IntoChat.Software.Settings.Internal.Panes;
using IntoChat.Telemetry;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Settings.Internal;

[GenerateSerializer, Alias("settings.vault-prompt-state")]
internal sealed record SecureVaultWindowState(
    [property: Id(0)] string SecretName = "",
    [property: Id(1)] string DisplayLabel = "",
    [property: Id(2)] bool HasDraftValue = false,
    [property: Id(3)] bool IsRotation = false,
    [property: Id(4)] string? StatusMessage = null,
    [property: Id(5)] bool LastWriteSucceeded = false,
    [property: Id(6)] string? LastSavedMaskedTail = null)
{
    public SecureVaultWindowState() : this("", "", false, false, null, false, null) { }
}

[Signal("vault-prompt.open")]
public sealed record OpenVaultPromptSignal(string? Section = null, string? Input = null) : Signal;

[Signal("vault-prompt.prepare")]
public sealed record PrepareVaultPromptSignal(string SecretName = "", string DisplayLabel = "", bool IsRotation = false) : Signal;

[Signal("vault-prompt.set-name")]
public sealed record SetVaultPromptNameSignal(string Value = "") : Signal;

[Signal("vault-prompt.stage-secret")]
public sealed record StageVaultPromptSecretSignal(string Value = "") : Signal;

[Signal("vault-prompt.save")]
public sealed record CommitVaultPromptSecretSignal(string? Name = null, string? Value = null, bool? IsRotation = null) : Signal;

[Signal("vault-prompt.cancel")]
public sealed record CancelVaultPromptSignal : Signal;

[GrainType("app.vault-prompt")]
[OwnerSurface]
[Screen("app.vault-prompt", Title = "Add Secret to PIN-Vault", Icon = "shield-check", Category = "Security", Role = WindowRole.Sheet, Width = 480, Height = 440, MinWidth = 400, MinHeight = 360, Placement = WindowPlacement.CenterParent)]
internal sealed class SecureVaultWindowScreen(
    [PersistentState("settings-vault-prompt", "brain-state")] IPersistentState<SecureVaultWindowState> state,
    ISecretVaultPort? vault = null)
    : Screen<SecureVaultWindowState>(state), ISecureVaultWindowScreen
{
    // Ephemeral activation-only field: raw secret plaintext NEVER enters IPersistentState, View JSON, or logs.
    private string _ephemeralSecretValue = string.Empty;

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<SecureVaultWindowScreen>(
        "vault-prompt",
        "1.0.0",
        description: "Isolated capture-guarded PIN-Vault window for adding or rotating secrets.",
        operations:
        [
            new("open", "Open the isolated PIN-Vault secret prompt."),
            new("save", "Store or rotate a secret in PIN-Vault."),
            new("cancel", "Clear staged input and close the prompt."),
        ]);

    protected override View Render(SecureVaultWindowState s) => new(
        s.IsRotation ? "Rotate Secret in PIN-Vault" : "Add Secret to PIN-Vault",
        new ModalOverlay(
            Key: "modal:vault-prompt",
            Title: s.IsRotation && !string.IsNullOrWhiteSpace(s.SecretName)
                ? $"Rotate Secret · {s.SecretName}"
                : "Add Secret to PIN-Vault",
            Width: 520,
            SecureCaptureGuard: true,
            OnClose: Sends(new CancelVaultPromptSignal()),
            Content: Layout.VStack(
                Space.Md,
                new Banner(
                    Key: "banner:capture-guard",
                    Title: "Isolated PIN-Vault Window",
                    Message: "Only you see this window. Assistant never sees what you type.",
                    Tone: "success"),
                new TextBox(
                    Key: "textbox:secret-name",
                    Label: "Secret Name",
                    Value: s.SecretName,
                    Placeholder: "OPENROUTER_API_KEY",
                    OnSubmit: Sends(new SetVaultPromptNameSignal()),
                    LiveChange: true),
                new TextBox(
                    Key: "textbox:secret-value",
                    Label: "Secret Value",
                    Kind: TextBoxKind.Secret,
                    Value: "",
                    Placeholder: s.HasDraftValue ? "Secret staged in memory — click Save to Vault" : "Paste API key or token...",
                    OnSubmit: Sends(new StageVaultPromptSecretSignal()),
                    LiveChange: true),
                Layout.HStack(
                    Space.Sm,
                    new Button("btn:cancel-secret", "Cancel", Variant: ButtonVariant.Secondary).Sends(new CancelVaultPromptSignal()),
                    new Button("btn:save-secret", "Save to Vault", Variant: ButtonVariant.Primary, Icon: "shield-check").Sends(new CommitVaultPromptSecretSignal())),
                !string.IsNullOrWhiteSpace(s.StatusMessage)
                    ? new StatusPill(s.LastWriteSucceeded ? StatusKind.Done : StatusKind.Error, s.StatusMessage)
                    : null)));

    [On]
    public Task On(OpenVaultPromptSignal msg)
    {
        var preset = (msg.Input ?? msg.Section ?? string.Empty).Trim();
        return Show(State with
        {
            SecretName = preset.Length > 0 ? preset : State.SecretName,
            StatusMessage = null,
        });
    }

    [On]
    public Task On(PrepareVaultPromptSignal msg)
    {
        _ephemeralSecretValue = string.Empty;
        return Show(State with
        {
            SecretName = (msg.SecretName ?? string.Empty).Trim(),
            DisplayLabel = (msg.DisplayLabel ?? string.Empty).Trim(),
            HasDraftValue = false,
            IsRotation = msg.IsRotation,
            StatusMessage = null,
            LastWriteSucceeded = false,
        });
    }

    [On]
    public Task On(SetVaultPromptNameSignal msg)
        => Show(State with { SecretName = (msg.Value ?? string.Empty).Trim(), StatusMessage = null });

    [On]
    public Task On(StageVaultPromptSecretSignal msg)
    {
        _ephemeralSecretValue = (msg.Value ?? string.Empty).Trim();
        return Show(State with
        {
            HasDraftValue = _ephemeralSecretValue.Length > 0,
            StatusMessage = null,
        });
    }

    [On]
    public async Task On(CommitVaultPromptSecretSignal msg)
    {
        var name = (!string.IsNullOrWhiteSpace(msg.Name) ? msg.Name : State.SecretName).Trim();
        var secret = !string.IsNullOrWhiteSpace(msg.Value) ? msg.Value.Trim() : _ephemeralSecretValue;
        _ephemeralSecretValue = string.Empty;

        if (name.Length == 0 || secret.Length == 0)
        {
            await Show(State with
            {
                HasDraftValue = false,
                LastWriteSucceeded = false,
                StatusMessage = "Enter both a secret name and value before saving.",
            });
            return;
        }

        var label = string.IsNullOrWhiteSpace(State.DisplayLabel) ? FormatSecretLabel(name) : State.DisplayLabel;
        var isRotation = msg.IsRotation ?? State.IsRotation;

        if (vault is not null && IsAttached)
        {
            var res = await vault.Set(name, label, secret, CancellationToken.None);
            if (res.Status != SecretVaultStatus.Ok)
            {
                await Show(State with
                {
                    HasDraftValue = false,
                    LastWriteSucceeded = false,
                    StatusMessage = "PIN-Vault requires direct owner presence. Assistant cannot write secrets.",
                });
                return;
            }

            if (TryMapProviderId(name, out var providerId))
            {
                var providerSlot = $"provider.{providerId}.api_key";
                if (!string.Equals(name, providerSlot, StringComparison.OrdinalIgnoreCase))
                {
                    _ = await vault.Set(providerSlot, label, secret, CancellationToken.None);
                }

                await TryNotifyProviderConfiguredAsync(providerId, configured: true);
            }
        }

        var maskedTail = MaskSecretTail(secret);
        IntoChatTelemetry.VaultSecretWrites.Add(1);
        if (isRotation)
        {
            IntoChatTelemetry.VaultSecretRotations.Add(1);
        }

        await TrySyncSettingsAsync(new SyncVaultSecretSummarySignal(name, label, maskedTail, isRotation));

        if (TryMapProviderId(name, out var cloudProviderId))
        {
            await TryNotifyOnboardingCloudSavedAsync(cloudProviderId, name);
        }

        await Show(State with
        {
            SecretName = name,
            DisplayLabel = label,
            HasDraftValue = false,
            IsRotation = false,
            LastWriteSucceeded = true,
            LastSavedMaskedTail = maskedTail,
            StatusMessage = $"Saved {name} ({maskedTail}) to PIN-Vault.",
        });
    }

    [On]
    public Task On(CancelVaultPromptSignal _)
    {
        _ephemeralSecretValue = string.Empty;
        return Show(State with
        {
            HasDraftValue = false,
            IsRotation = false,
            StatusMessage = "Cancelled.",
            LastWriteSucceeded = true,
        });
    }

    private async Task TrySyncSettingsAsync(SyncVaultSecretSummarySignal signal)
    {
        if (!IsAttached) { return; }
        try
        {
            await Get<ISettingsScreen>("default").Dispatch(Sends(signal));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }
    }

    private async Task TryNotifyProviderConfiguredAsync(string providerId, bool configured)
    {
        if (!IsAttached) { return; }
        try
        {
            await ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey))
                .SetProviderConfiguredAsync(providerId, configured);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }
    }

    private async Task TryNotifyOnboardingCloudSavedAsync(string providerId, string secretName)
    {
        if (!IsAttached) { return; }
        try
        {
            await Get<IOnboardingScreen>("default")
                .Dispatch(Sends(new CloudProviderSavedSignal(providerId, secretName)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }
    }

    internal static string MaskSecretTail(string secret)
    {
        var runes = secret.EnumerateRunes().ToArray();
        return runes.Length < 8
            ? "••••••••"
            : "••••" + string.Concat(runes[^4..].Select(static r => r.ToString()));
    }

    internal static string FormatSecretLabel(string name) => name.Trim().ToUpperInvariant() switch
    {
        "OPENAI_API_KEY" or "PROVIDER.OPENAI.API_KEY" => "OpenAI API Key",
        "ANTHROPIC_API_KEY" or "PROVIDER.ANTHROPIC.API_KEY" => "Anthropic API Key",
        "GOOGLE_API_KEY" or "GEMINI_API_KEY" or "PROVIDER.GOOGLE.API_KEY" => "Google Gemini API Key",
        "OPENROUTER_API_KEY" or "PROVIDER.OPENROUTER.API_KEY" => "OpenRouter API Key",
        _ => name.Trim(),
    };

    internal static bool TryMapProviderId(string name, out string providerId)
    {
        var upper = name.Trim().ToUpperInvariant();
        if (upper.Contains("OPENROUTER", StringComparison.Ordinal)) { providerId = "openrouter"; return true; }
        if (upper.Contains("OPENAI", StringComparison.Ordinal)) { providerId = "openai"; return true; }
        if (upper.Contains("ANTHROPIC", StringComparison.Ordinal)) { providerId = "anthropic"; return true; }
        if (upper.Contains("GOOGLE", StringComparison.Ordinal) || upper.Contains("GEMINI", StringComparison.Ordinal)) { providerId = "google"; return true; }
        providerId = string.Empty;
        return false;
    }
}
