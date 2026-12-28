using IntoChat.Sdk.UI.Screens;

namespace IntoChat.Sdk.UI.Controls;

public sealed record ModalOverlay(
    string Key,
    string Title,
    Node Content,
    double Width = 520,
    bool SecureCaptureGuard = false,
    Command? OnClose = null) : Node;

public sealed record Drawer(
    string Key,
    string Title,
    Node Content,
    double Width = 380,
    Command? OnClose = null) : Node;

public sealed record Popover(
    string Key,
    Node Anchor,
    Node Content,
    bool Open = false,
    Command? OnDismiss = null) : Node;


public sealed record ProviderModelItem(
    string ModelId,
    string DisplayName,
    string Subtitle,
    bool Selected = false,
    bool IsLocal = false,
    IReadOnlyList<string>? Tags = null);

public sealed record ProviderPickerGroup(
    string ProviderId,
    string DisplayName,
    string BrandAsset,
    bool IsConfigured,
    string? AuthMode = null,
    string? StatusDetail = null,
    IReadOnlyList<ProviderModelItem>? Models = null);

public sealed record ProviderModelPicker(
    string Key,
    IReadOnlyList<ProviderPickerGroup> Providers,
    string SelectedModelId,
    string? SelectedProviderId = null,
    string? SearchQuery = null,
    Command? OnSelectModel = null,
    Command? OnManageProviders = null) : Node;
