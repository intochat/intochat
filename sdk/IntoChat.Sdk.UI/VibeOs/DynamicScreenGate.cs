namespace IntoChat.UI.VibeOs;

public sealed record DynamicScreenGateResult(
    bool Allowed,
    IReadOnlyList<string> Violations);

public static class DynamicScreenGate
{
    public static readonly IReadOnlySet<string> RestrictedPermissions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "shell.exec",
        "fs.write.system",
        "secrets.export",
        "network.raw",
        "kernel.admin",
    };

    public static DynamicScreenGateResult Evaluate(
        A2UiDocument document,
        IReadOnlySet<string> wiredActions,
        IReadOnlySet<string>? consentedPermissions = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(wiredActions);

        var violations = new List<string>();

        foreach (var error in document.ParseErrors) { violations.Add($"parse:{error}"); }
        foreach (var deadKey in document.DeadButtonKeys) { violations.Add($"dead-button:{deadKey}"); }

        foreach (var permission in document.DeclaredPermissions)
        {
            if (RestrictedPermissions.Contains(permission)) { violations.Add($"restricted-permission:{permission}"); continue; }
            if (consentedPermissions is null || !consentedPermissions.Contains(permission)) { violations.Add($"unconsented-permission:{permission}"); }
        }

        WalkNode(document.View.Root, wiredActions, violations);
        return new DynamicScreenGateResult(violations.Count == 0, violations);
    }

    private static void WalkNode(Node? node, IReadOnlySet<string> wiredActions, List<string> violations)
    {
        switch (node)
        {
            case null:
                return;
            case Column col:
                WalkAll(col.Children, wiredActions, violations);
                break;
            case Row row:
                WalkAll(row.Children, wiredActions, violations);
                break;
            case Grid grid:
                WalkAll(grid.Children, wiredActions, violations);
                break;
            case Surface surface:
                WalkAll(surface.Children, wiredActions, violations);
                break;
            case SplitPane split:
                WalkNode(split.Leading, wiredActions, violations);
                WalkNode(split.Trailing, wiredActions, violations);
                break;
            case Card card:
                WalkNode(card.Header, wiredActions, violations);
                WalkAll(card.Children, wiredActions, violations);
                WalkNode(card.Footer, wiredActions, violations);
                break;
            case ActionRowNode row:
                WalkAll(row.Actions, wiredActions, violations);
                break;
            case AppShellNode shell:
                WalkNode(shell.Sidebar, wiredActions, violations);
                WalkNode(shell.Toolbar, wiredActions, violations);
                WalkNode(shell.Body, wiredActions, violations);
                WalkNode(shell.Inspector, wiredActions, violations);
                break;
            case Button button:
                ValidateButton(button.Key, button.Command, button.Intent, wiredActions, violations);
                break;
            case IconButton iconButton:
                ValidateButton(iconButton.Key, iconButton.Command, iconButton.Intent, wiredActions, violations);
                break;
            case Field field when field.OnSubmit is not null:
                ValidateCommand(field.Key, field.OnSubmit, wiredActions, violations);
                break;
            case Toggle toggle:
                ValidateCommand(toggle.Key, toggle.OnToggle, wiredActions, violations);
                break;
            case CheckBox checkBox:
                ValidateCommand(checkBox.Key, checkBox.OnToggle, wiredActions, violations);
                break;
            case Slider slider:
                ValidateCommand(slider.Key, slider.OnChange, wiredActions, violations);
                break;
            case Select select:
                ValidateCommand(select.Key, select.OnSelect, wiredActions, violations);
                break;
            case Tabs tabs:
                ValidateCommand(tabs.Key, tabs.OnSelect, wiredActions, violations);
                break;
            case NavItemNode nav when nav.Command is not null:
                ValidateCommand(nav.Key, nav.Command, wiredActions, violations);
                break;
            case InfoBar info:
                if (info.Action is not null) { WalkNode(info.Action, wiredActions, violations); }
                if (info.Close is not null) { ValidateCommand(info.Key, info.Close, wiredActions, violations); }
                break;
        }
    }

    private static void WalkAll(IReadOnlyList<Node> nodes, IReadOnlySet<string> wiredActions, List<string> violations)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            WalkNode(nodes[i], wiredActions, violations);
        }
    }

    private static void ValidateButton(
        string key,
        Command? command,
        Intent? intent,
        IReadOnlySet<string> wiredActions,
        List<string> violations)
    {
        if (intent is not null)
        {
            return;
        }

        if (command is null || string.IsNullOrWhiteSpace(command.Signal) || string.IsNullOrWhiteSpace(command.Target))
        {
            violations.Add($"dead-button:{key}");
            return;
        }

        ValidateCommand(key, command, wiredActions, violations);
    }

    private static void ValidateCommand(
        string key,
        Command command,
        IReadOnlySet<string> wiredActions,
        List<string> violations)
    {
        if (string.IsNullOrWhiteSpace(command.Signal) || !wiredActions.Contains(command.Signal))
        {
            violations.Add($"unwired-action:{key}:{command.Signal}");
        }
    }
}
