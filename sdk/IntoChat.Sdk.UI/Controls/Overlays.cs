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
    Command? OnClose = null,
    string? Subtitle = null) : Node;

public sealed record Popover(
    string Key,
    Node Anchor,
    Node Content,
    bool Open = false,
    Command? OnDismiss = null,
    string Placement = "below",
    string? Title = null) : Node;

public sealed record ContentDialog(
    string Key,
    string Title,
    string? Body = null,
    Node? Content = null,
    IReadOnlyList<Node>? Actions = null,
    double Width = 360) : Node
{
    public bool Equals(ContentDialog? other) =>
        other is not null
        && Key == other.Key
        && Title == other.Title
        && Body == other.Body
        && Equals(Content, other.Content)
        && Width.Equals(other.Width)
        && SequenceHash.Equal(Actions, other.Actions);

    public override int GetHashCode() => HashCode.Combine(Key, Title, Body, Width, Actions?.Count ?? 0);
}

public sealed record HydrationBanner(
    string Key,
    string ModelName,
    double Progress,
    bool IsReady = false,
    bool IsVerifying = false,
    string? SpeedLabel = null,
    string? EtaLabel = null,
    Command? OnInstantBridge = null,
    Command? OnImportOfflinePack = null,
    Command? OnDismiss = null) : Node;

public sealed record ActivityRunningEntry(
    string Kind,
    string Id,
    string Title,
    string Phase,
    double? Progress = null,
    string? Detail = null,
    bool CanPause = false,
    bool CanResume = false,
    bool CanCancel = true);

public sealed record ActivityNotificationEntry(
    string Id,
    string Title,
    string Body,
    string Category,
    bool Read = false,
    string? ActionUrl = null);

public sealed record ActivityCenter(
    string Key,
    IReadOnlyList<ActivityRunningEntry>? Running = null,
    IReadOnlyList<ActivityNotificationEntry>? Notifications = null,
    string? PrimaryLabel = null,
    bool Open = false,
    Command? OnToggle = null,
    Command? OnAction = null,
    Command? OnMarkRead = null,
    Command? OnMarkAllRead = null,
    Command? OnClearNotifications = null,
    Command? OnOpenActionUrl = null) : Node
{
    public bool Equals(ActivityCenter? other) =>
        other is not null
        && Key == other.Key
        && PrimaryLabel == other.PrimaryLabel
        && Open == other.Open
        && Equals(OnToggle, other.OnToggle)
        && Equals(OnAction, other.OnAction)
        && Equals(OnMarkRead, other.OnMarkRead)
        && Equals(OnMarkAllRead, other.OnMarkAllRead)
        && Equals(OnClearNotifications, other.OnClearNotifications)
        && Equals(OnOpenActionUrl, other.OnOpenActionUrl)
        && SequenceHash.Equal(Running, other.Running)
        && SequenceHash.Equal(Notifications, other.Notifications);

    public override int GetHashCode() =>
        HashCode.Combine(Key, PrimaryLabel, Open, Running?.Count ?? 0, Notifications?.Count ?? 0);
}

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
    Command? OnManageProviders = null,
    Command? OnClose = null) : Node;
