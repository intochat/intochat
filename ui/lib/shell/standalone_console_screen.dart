import 'package:intochat_os_flutter_shell/controls/display/ic_key_cap.dart';
import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_app_tile.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_text_box.dart';
import 'package:intochat_os_flutter_shell/shell/console_catalog.dart';

export 'package:intochat_os_flutter_shell/shell/console_catalog.dart';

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
    if (q.isEmpty) return kConsoleQuickActions;
    return kConsoleQuickActions
        .where(
          (a) =>
              a.label.toLowerCase().contains(q) ||
              a.command.toLowerCase().contains(q) ||
              a.group.toLowerCase().contains(q) ||
              a.keywords.toLowerCase().contains(q),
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
          color: t.colors.vellum,
          borderRadius: BorderRadius.circular(20),
          border: Border.all(color: t.colors.borderSpecular),
          boxShadow: t.elevation.xl,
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
                      brandAsset: 'assets/icons/svg/command_center.svg',
                      icon: 'terminal',
                      size: 24,
                    ),
                    Expanded(child: Text('Command Center', style: t.type.h3)),
                    const IcBadge(label: 'AutoFocus [0]'),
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
                      'Search all apps, studios, settings, or ask Assistant…',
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
                if (trimmedQuery.isEmpty) _buildOsAppGrid(t),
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
            brandAsset: 'assets/icons/svg/chat.svg',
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

  Widget _buildOsAppGrid(IcThemeData t) {
    final apps = kConsoleQuickActions
        .where((a) => a.group == 'App')
        .take(8)
        .toList();
    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: t.space.p6,
      children: [
        Text('OS APPS', style: t.type.overline),
        Wrap(
          spacing: t.space.p8,
          runSpacing: t.space.p8,
          children: [
            for (final app in apps)
              NakedButton(
                onPressed: () => _submit(app.command),
                builder: (_, state, _) => Container(
                  width: 78,
                  padding: EdgeInsets.symmetric(
                    horizontal: t.space.p6,
                    vertical: t.space.p8,
                  ),
                  decoration: BoxDecoration(
                    color: state.isHovered
                        ? t.colors.accentSoft
                        : t.colors.surface,
                    borderRadius: BorderRadius.circular(12),
                    border: Border.all(
                      color: state.isHovered
                          ? t.colors.accent
                          : t.colors.border,
                    ),
                  ),
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    spacing: 4,
                    children: [
                      IcAppTile(
                        brandAsset: app.brandAsset,
                        icon: app.icon,
                        size: 26,
                      ),
                      Text(
                        app.label.split(' ').first,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: t.type.caption,
                      ),
                    ],
                  ),
                ),
              ),
          ],
        ),
      ],
    );
  }

  Widget _buildActionRow(
    IcThemeData t,
    ConsoleQuickAction item,
    bool selected,
  ) => NakedButton(
    onPressed: () => _submit(item.command),
    builder: (_, state, _) => Container(
      padding: EdgeInsets.symmetric(
        horizontal: t.space.p8,
        vertical: t.space.p8,
      ),
      decoration: BoxDecoration(
        color: selected
            ? t.colors.accentSoft
            : state.isHovered
            ? t.colors.recessed
            : const Color(0x00000000),
        borderRadius: BorderRadius.circular(t.radii.controlV81),
      ),
      child: Row(
        spacing: t.space.p10,
        children: [
          Container(
            width: 3,
            height: 18,
            decoration: BoxDecoration(
              color: selected ? t.colors.accent : const Color(0x00000000),
              borderRadius: BorderRadius.circular(2),
            ),
          ),
          IcAppTile(brandAsset: item.brandAsset, icon: item.icon, size: 28),
          Expanded(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  item.label,
                  style: t.type.controlLabel.copyWith(
                    color: selected ? t.colors.accent : t.colors.ink,
                    fontWeight: selected ? FontWeight.w600 : FontWeight.w500,
                  ),
                ),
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
