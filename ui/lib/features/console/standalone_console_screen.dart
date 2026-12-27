import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../core/design/ic_app_tile.dart';
import '../../core/design/ic_theme.dart';
import '../../core/kit/ic_button.dart';
import '../../core/kit/ic_setting_row.dart';
import '../../core/kit/ic_status.dart';
import '../../core/kit/ic_text_box.dart';

@immutable
final class ConsoleQuickAction {
  const ConsoleQuickAction({
    required this.id,
    required this.label,
    required this.group,
    required this.icon,
    required this.brandAsset,
    required this.command,
    this.shortcut = 'Enter',
  });

  final String id, label, group, icon, brandAsset, command, shortcut;
}

final class StandaloneConsoleScreen extends StatefulWidget {
  const StandaloneConsoleScreen({
    super.key,
    required this.onSubmit,
    required this.onDismiss,
  });

  final ValueChanged<String> onSubmit;
  final VoidCallback onDismiss;

  @override
  State<StandaloneConsoleScreen> createState() =>
      _StandaloneConsoleScreenState();
}

final class _StandaloneConsoleScreenState
    extends State<StandaloneConsoleScreen> {
  static const _quickActions = [
    ConsoleQuickAction(
      id: 'profile',
      label: 'Owner Profile & 2FA',
      group: 'Profile',
      icon: 'user',
      brandAsset: 'assets/icons/apps/profile.png',
      command: '/open settings',
    ),
    ConsoleQuickAction(
      id: 'settings',
      label: 'Open Settings',
      group: 'Setting',
      icon: 'settings',
      brandAsset: 'assets/icons/apps/settings.png',
      command: '/open settings',
      shortcut: 'Ctrl+,',
    ),
    ConsoleQuickAction(
      id: 'gridcraft',
      label: 'GridCraft — Book1.xlsx',
      group: 'Recent File',
      icon: 'table',
      brandAsset: 'assets/brands/artcraft/gridcraft.png',
      command: '/open gridcraft',
    ),
    ConsoleQuickAction(
      id: 'devtools',
      label: 'DevTools · Aspire & Orleans',
      group: 'App',
      icon: 'code-xml',
      brandAsset: 'assets/icons/apps/devtools.png',
      command: '/open devtools',
    ),
    ConsoleQuickAction(
      id: 'new-chat',
      label: 'New Chat',
      group: 'Commands',
      icon: 'messages-square',
      brandAsset: 'assets/icons/apps/chat.png',
      command: '/new',
    ),
    ConsoleQuickAction(
      id: 'marketplace',
      label: 'Open Marketplace',
      group: 'App',
      icon: 'store',
      brandAsset: 'assets/icons/apps/marketplace.png',
      command: '/open marketplace',
    ),
    ConsoleQuickAction(
      id: 'files',
      label: 'Open Files',
      group: 'App',
      icon: 'folder',
      brandAsset: 'assets/icons/apps/files.png',
      command: '/open files',
    ),
    ConsoleQuickAction(
      id: 'figcraft',
      label: 'Open FigCraft',
      group: 'Studio',
      icon: 'layers',
      brandAsset: 'assets/brands/artcraft/figcraft.png',
      command: '/open figcraft',
    ),
    ConsoleQuickAction(
      id: 'effectcraft',
      label: 'Open EffectCraft',
      group: 'Studio',
      icon: 'sparkles',
      brandAsset: 'assets/brands/artcraft/effectcraft.png',
      command: '/open effectcraft',
    ),
    ConsoleQuickAction(
      id: 'calls',
      label: 'Open Calls',
      group: 'App',
      icon: 'phone',
      brandAsset: 'assets/icons/apps/calls.png',
      command: '/open calls',
    ),
    ConsoleQuickAction(
      id: 'toggle-theme',
      label: 'Dark Mode',
      group: 'Setting · Appearance',
      icon: 'moon',
      brandAsset: 'assets/icons/apps/settings.png',
      command: '/toggle theme',
    ),
    ConsoleQuickAction(
      id: 'toggle-orb',
      label: 'Show / Hide Floating Companion',
      group: 'Quick Toggles',
      icon: 'sparkles',
      brandAsset: 'assets/icons/apps/companion.png',
      command: '/toggle companion',
    ),
  ];

  final TextEditingController _controller = TextEditingController();
  String _query = '';
  int _selectedIndex = 0;

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  List<ConsoleQuickAction> get _filtered {
    final q = _query.trim().toLowerCase();
    if (q.isEmpty) return _quickActions;
    return _quickActions
        .where(
          (a) =>
              a.label.toLowerCase().contains(q) ||
              a.command.toLowerCase().contains(q) ||
              a.group.toLowerCase().contains(q),
        )
        .toList();
  }

  void _submit(String raw) {
    final text = raw.trim();
    if (text.isEmpty) return;
    _controller.clear();
    setState(() {
      _query = '';
      _selectedIndex = 0;
    });
    widget.onSubmit(text);
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final items = _filtered;
    final trimmedQuery = _query.trim();
    final clampedIndex = items.isEmpty
        ? 0
        : _selectedIndex.clamp(0, items.length - 1);

    return Focus(
      onKeyEvent: (_, event) {
        if (event is! KeyDownEvent) return KeyEventResult.ignored;
        if (event.logicalKey == LogicalKeyboardKey.escape) {
          widget.onDismiss();
          return KeyEventResult.handled;
        }
        if (event.logicalKey == LogicalKeyboardKey.arrowDown &&
            items.isNotEmpty) {
          setState(() => _selectedIndex = (clampedIndex + 1) % items.length);
          return KeyEventResult.handled;
        }
        if (event.logicalKey == LogicalKeyboardKey.arrowUp &&
            items.isNotEmpty) {
          setState(
            () => _selectedIndex =
                (clampedIndex - 1 + items.length) % items.length,
          );
          return KeyEventResult.handled;
        }
        return KeyEventResult.ignored;
      },
      child: Container(
        decoration: BoxDecoration(
          color: t.colors.surface.withValues(alpha: 0.96),
          borderRadius: BorderRadius.circular(16),
          border: Border.all(color: t.colors.borderStrong),
        ),
        child: SafeArea(
          child: Padding(
            padding: EdgeInsets.all(t.space.p16),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: t.space.p12,
              children: [
                Row(
                  spacing: t.space.p10,
                  children: [
                    const IcAppTile(
                      brandAsset: 'assets/icons/apps/command_center.png',
                      icon: 'terminal',
                      size: 24,
                    ),
                    Expanded(child: Text('Command Center', style: t.type.h3)),
                    const IcKeyCap(label: 'Ctrl + /'),
                    IcIconButton(
                      icon: 'x',
                      tooltip: 'Close (Esc)',
                      size: 28,
                      onPressed: widget.onDismiss,
                    ),
                  ],
                ),
                IcTextBox(
                  semanticsId: 'console/textbox:query',
                  controller: _controller,
                  autofocus: true,
                  kind: IcTextBoxKind.search,
                  placeholder:
                      'Search apps, files, settings, or ask Assistant…',
                  onChanged: (v) => setState(() {
                    _query = v;
                    _selectedIndex = 0;
                  }),
                  onSubmitted: (raw) {
                    if (items.isNotEmpty &&
                        _query.trim().isNotEmpty &&
                        !raw.startsWith('/')) {
                      _submit(items[clampedIndex].command);
                    } else {
                      _submit(raw);
                    }
                  },
                ),
                Expanded(
                  child: ListView(
                    children: [
                      if (items.isEmpty && trimmedQuery.isNotEmpty)
                        _buildAskAssistantRow(t, trimmedQuery)
                      else
                        for (var i = 0; i < items.length; i++)
                          _buildActionRow(t, items[i], i == clampedIndex),
                    ],
                  ),
                ),
                Container(
                  padding: EdgeInsets.only(top: t.space.p8),
                  decoration: BoxDecoration(
                    border: Border(top: BorderSide(color: t.colors.border)),
                  ),
                  child: Row(
                    spacing: t.space.p12,
                    children: [
                      const IcKeyCap(label: '↑↓'),
                      Text('Navigate', style: t.type.caption),
                      const IcKeyCap(label: '↵'),
                      Text('Run', style: t.type.caption),
                      const IcKeyCap(label: 'Esc'),
                      Text('Close', style: t.type.caption),
                    ],
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }

  Widget _buildAskAssistantRow(IcThemeData t, String query) => NakedButton(
    semanticLabel: 'console/row:ask-assistant',
    onPressed: () => _submit(query),
    builder: (_, _, _) => Container(
      padding: EdgeInsets.symmetric(
        horizontal: t.space.p10,
        vertical: t.space.p10,
      ),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.button),
        border: Border.all(color: t.colors.accent),
      ),
      child: Row(
        spacing: t.space.p10,
        children: [
          const IcAppTile(
            brandAsset: 'assets/icons/apps/chat.png',
            icon: 'messages-square',
            size: 28,
          ),
          Expanded(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text('Ask Assistant: "$query"', style: t.type.controlLabel),
                Text('Default Assistant Action', style: t.type.caption),
              ],
            ),
          ),
          const IcBadge(label: 'Enter'),
        ],
      ),
    ),
  );

  Widget _buildActionRow(
    IcThemeData t,
    ConsoleQuickAction item,
    bool selected,
  ) => NakedButton(
    onPressed: () => _submit(item.command),
    builder: (_, state, _) => Container(
      padding: EdgeInsets.symmetric(
        horizontal: t.space.p10,
        vertical: t.space.p8,
      ),
      decoration: BoxDecoration(
        color: selected || state.isHovered
            ? t.colors.recessed
            : const Color(0x00000000),
        borderRadius: BorderRadius.circular(t.radii.button),
      ),
      child: Row(
        spacing: t.space.p10,
        children: [
          IcAppTile(brandAsset: item.brandAsset, icon: item.icon, size: 28),
          Expanded(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(item.label, style: t.type.controlLabel),
                Text(item.group, style: t.type.caption),
              ],
            ),
          ),
          IcBadge(label: item.shortcut),
        ],
      ),
    ),
  );
}
