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
