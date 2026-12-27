import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../core/design/ic_icon.dart';
import '../../core/design/ic_theme.dart';
import '../../core/kit/ic_button.dart';
import '../../core/kit/ic_lottie.dart';
import '../../core/kit/ic_setting_row.dart';
import '../../core/kit/ic_text_box.dart';

@immutable
final class ConsoleQuickAction {
  const ConsoleQuickAction({
    required this.id,
    required this.label,
    required this.group,
    required this.icon,
    required this.command,
  });

  final String id;
  final String label;
  final String group;
  final String icon;
  final String command;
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
      id: 'new-chat',
      label: 'New Chat with Ino',
      group: 'Commands',
      icon: 'messages-square',
      command: '/new',
    ),
    ConsoleQuickAction(
      id: 'marketplace',
      label: 'Open Marketplace',
      group: 'Apps & Studios',
      icon: 'store',
      command: '/open marketplace',
    ),
    ConsoleQuickAction(
      id: 'gridcraft',
      label: 'Open GridCraft (WASM)',
      group: 'Apps & Studios',
      icon: 'table',
      command: '/open gridcraft',
    ),
    ConsoleQuickAction(
      id: 'figcraft',
      label: 'Open FigCraft (WASM)',
      group: 'Apps & Studios',
      icon: 'layers',
      command: '/open figcraft',
    ),
    ConsoleQuickAction(
      id: 'effectcraft',
      label: 'Open EffectCraft (WASM)',
      group: 'Apps & Studios',
      icon: 'sparkles',
      command: '/open effectcraft',
    ),
    ConsoleQuickAction(
      id: 'settings',
      label: 'Open Settings',
      group: 'Apps & Studios',
      icon: 'sliders',
      command: '/open settings',
    ),
    ConsoleQuickAction(
      id: 'calls',
      label: 'Open Calls',
      group: 'Apps & Studios',
      icon: 'phone',
      command: '/open calls',
    ),
    ConsoleQuickAction(
      id: 'toggle-theme',
      label: 'Toggle Light / Dark Theme',
      group: 'Quick Toggles',
      icon: 'sun',
      command: '/toggle theme',
    ),
    ConsoleQuickAction(
      id: 'toggle-orb',
      label: 'Show / Hide Floating Companion',
      group: 'Quick Toggles',
      icon: 'sparkles',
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
                    const IcLottie(
                      asset: 'assets/lottie/mascots/ino/ino_idle.json',
                      width: 24,
                      height: 24,
                    ),
                    Expanded(child: Text('IntoChat Console', style: t.type.h3)),
                    IcIconButton(
                      icon: 'x',
                      tooltip: 'Close (Esc)',
                      size: 28,
                      onPressed: widget.onDismiss,
                    ),
                  ],
                ),
                IcTextBox(
                  semanticsId: 'console/textbox:command',
                  controller: _controller,
                  autofocus: true,
                  kind: IcTextBoxKind.search,
                  placeholder:
                      'Ask Ino, launch GridCraft/FigCraft, or toggle settings…',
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
                      for (var i = 0; i < items.length; i++)
                        NakedButton(
                          onPressed: () => _submit(items[i].command),
                          builder: (_, state, _) => Container(
                            padding: EdgeInsets.symmetric(
                              horizontal: t.space.p10,
                              vertical: t.space.p8,
                            ),
                            decoration: BoxDecoration(
                              color: i == clampedIndex || state.isHovered
                                  ? t.colors.recessed
                                  : const Color(0x00000000),
                              borderRadius: BorderRadius.circular(
                                t.radii.button,
                              ),
                            ),
                            child: Row(
                              spacing: t.space.p10,
                              children: [
                                IcIcon(
                                  name: items[i].icon,
                                  size: 15,
                                  color: t.colors.accent,
                                ),
                                Expanded(
                                  child: Text(
                                    items[i].label,
                                    style: t.type.controlLabel,
                                  ),
                                ),
                                Text(items[i].group, style: t.type.caption),
                                Text(items[i].command, style: t.type.codeSmall),
                              ],
                            ),
                          ),
                        ),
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
}
