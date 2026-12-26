part of 'command_palette.dart';

extension _CommandPaletteActions on _CommandPaletteState {
  List<CommandPaletteAction> _actionsForEntry(CommandPaletteEntry entry) {
    final appId = entry.appId;
    if (appId == null || appId.isEmpty) return const [];
    final isPinned =
        widget.pinnedAppIds.contains(appId) ||
        _CommandPaletteState._pinnedIds.contains(appId.toLowerCase());
    return [
      CommandPaletteAction(
        id: 'action:open',
        label: 'Open',
        icon: LucideIcons.cornerDownLeft,
        shortcut: '↵',
        onRun: entry.onRun,
      ),
      if (widget.onOpenInNewWindow != null)
        CommandPaletteAction(
          id: 'action:new-window',
          label: 'Open in New Native Window',
          icon: LucideIcons.externalLink,
          shortcut: '⇧↵',
          onRun: () {
            widget.onClose();
            widget.onOpenInNewWindow!(appId);
          },
        ),
      if (widget.onTogglePinApp != null)
        CommandPaletteAction(
          id: 'action:pin',
          label: isPinned ? 'Unpin' : 'Pin',
          icon: isPinned ? LucideIcons.pinOff : LucideIcons.pin,
          onRun: () {
            widget.onTogglePinApp!(appId);
            _rebuild(() => _actionsOpen = false);
          },
        ),
      CommandPaletteAction(
        id: 'action:settings',
        label: 'App Settings',
        icon: LucideIcons.settings,
        onRun: () {
          widget.onClose();
          if (widget.onOpenAppSettings != null) {
            widget.onOpenAppSettings!(appId);
          } else {
            widget.onLaunchApp?.call('settings');
          }
        },
      ),
      CommandPaletteAction(
        id: 'action:copy-link',
        label: 'Copy Share Link',
        icon: LucideIcons.link,
        onRun: () {
          Clipboard.setData(
            ClipboardData(text: 'https://intochat.io/a/intochat/$appId'),
          ).ignore();
          widget.onClose();
        },
      ),
    ];
  }

  KeyEventResult _handleKeyEvent(
    KeyEvent event,
    List<CommandPaletteEntry> entries,
    int safeIndex,
  ) {
    if (event is! KeyDownEvent) return KeyEventResult.ignored;
    final isMetaOrCtrl =
        HardwareKeyboard.instance.isMetaPressed ||
        HardwareKeyboard.instance.isControlPressed;
    if (isMetaOrCtrl &&
        event.logicalKey == LogicalKeyboardKey.period &&
        entries.isNotEmpty) {
      if (_actionsForEntry(entries[safeIndex]).isNotEmpty) {
        _rebuild(() {
          _actionsOpen = !_actionsOpen;
          _actionSelectedIndex = 0;
        });
        return KeyEventResult.handled;
      }
    }
    if (_actionsOpen && entries.isNotEmpty) {
      return _handleActionsKeyEvent(
        event,
        _actionsForEntry(entries[safeIndex]),
      );
    }
    if (event.logicalKey == LogicalKeyboardKey.escape) {
      widget.onClose();
      return KeyEventResult.handled;
    }
    if (event.logicalKey == LogicalKeyboardKey.arrowDown &&
        entries.isNotEmpty) {
      _rebuild(() => _selectedIndex = (_selectedIndex + 1) % entries.length);
      return KeyEventResult.handled;
    }
    if (event.logicalKey == LogicalKeyboardKey.arrowUp && entries.isNotEmpty) {
      _rebuild(
        () => _selectedIndex =
            (_selectedIndex - 1 + entries.length) % entries.length,
      );
      return KeyEventResult.handled;
    }
    if (event.logicalKey == LogicalKeyboardKey.enter) {
      return _handleEnterKey(entries, safeIndex);
    }
    return KeyEventResult.ignored;
  }

  KeyEventResult _handleEnterKey(
    List<CommandPaletteEntry> entries,
    int safeIndex,
  ) {
    final isMetaOrCtrl =
        HardwareKeyboard.instance.isMetaPressed ||
        HardwareKeyboard.instance.isControlPressed;
    if (isMetaOrCtrl && _text.text.trim().isNotEmpty) {
      final prompt = _text.text.trim();
      widget.onClose();
      widget.onAskIno?.call(prompt);
      return KeyEventResult.handled;
    }
    if (HardwareKeyboard.instance.isShiftPressed &&
        entries.isNotEmpty &&
        entries[safeIndex].onShiftEnter != null) {
      entries[safeIndex].onShiftEnter!();
      return KeyEventResult.handled;
    }
    if (entries.isNotEmpty) {
      entries[safeIndex].onRun();
      return KeyEventResult.handled;
    }
    return KeyEventResult.ignored;
  }

  KeyEventResult _handleActionsKeyEvent(
    KeyEvent event,
    List<CommandPaletteAction> actions,
  ) {
    if (actions.isEmpty) {
      _rebuild(() => _actionsOpen = false);
      return KeyEventResult.handled;
    }
    if (event.logicalKey == LogicalKeyboardKey.escape ||
        event.logicalKey == LogicalKeyboardKey.arrowLeft) {
      _rebuild(() => _actionsOpen = false);
      return KeyEventResult.handled;
    }
    if (event.logicalKey == LogicalKeyboardKey.arrowDown) {
      _rebuild(
        () =>
            _actionSelectedIndex = (_actionSelectedIndex + 1) % actions.length,
      );
      return KeyEventResult.handled;
    }
    if (event.logicalKey == LogicalKeyboardKey.arrowUp) {
      _rebuild(
        () => _actionSelectedIndex =
            (_actionSelectedIndex - 1 + actions.length) % actions.length,
      );
      return KeyEventResult.handled;
    }
    if (event.logicalKey == LogicalKeyboardKey.enter) {
      final safe = _actionSelectedIndex.clamp(0, actions.length - 1);
      actions[safe].onRun();
      return KeyEventResult.handled;
    }
    return KeyEventResult.ignored;
  }

  Widget _buildActionsSubmenu(
    UiColors c,
    UiTokens tokens,
    CommandPaletteEntry entry,
    List<CommandPaletteAction> actions,
  ) {
    final safe = _actionSelectedIndex.clamp(0, actions.length - 1);
    return Container(
      key: const ValueKey('command-palette-actions-menu'),
      margin: const EdgeInsets.fromLTRB(12, 6, 12, 8),
      padding: const EdgeInsets.all(6),
      decoration: BoxDecoration(
        color: c.surfaceElevated,
        borderRadius: BorderRadius.circular(tokens.card),
        border: Border.all(color: c.borderHairline),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(10, 4, 10, 6),
            child: Row(
              children: [
                Text(
                  'Actions · ${entry.label}',
                  style: UiType.textStyle(
                    11.5,
                    weight: FontWeight.w600,
                    color: c.textMuted,
                  ),
                ),
                const Spacer(),
                const UiKeyCap.flat('Esc'),
              ],
            ),
          ),
          for (var i = 0; i < actions.length; i++)
            _buildActionRow(c, tokens, actions[i], i, selected: i == safe),
        ],
      ),
    );
  }

  Widget _buildActionRow(
    UiColors c,
    UiTokens tokens,
    CommandPaletteAction action,
    int index, {
    required bool selected,
  }) => GestureDetector(
    key: ValueKey('command-palette-${action.id}'),
    onTap: action.onRun,
    child: MouseRegion(
      cursor: SystemMouseCursors.click,
      onEnter: (_) => _rebuild(() => _actionSelectedIndex = index),
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 7),
        decoration: BoxDecoration(
          color: selected ? c.selectedOverlay : UiColors.transparent,
          borderRadius: BorderRadius.circular(tokens.button),
        ),
        child: Row(
          children: [
            Icon(
              action.icon,
              size: 14,
              color: selected ? c.accent : c.textBody,
            ),
            const SizedBox(width: 8),
            Expanded(
              child: Text(
                action.label,
                style: UiType.textStyle(
                  13,
                  weight: selected ? FontWeight.w600 : FontWeight.w500,
                  color: c.textStrong,
                ),
              ),
            ),
            if (action.shortcut != null) UiKeyCap.flat(action.shortcut!),
          ],
        ),
      ),
    ),
  );
}
