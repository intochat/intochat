import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../core/design/ic_glyph.dart';
import '../../core/design/ic_icon.dart';
import '../../core/design/ic_theme.dart';
import '../../core/kit/ic_button.dart';
import '../../core/kit/ic_text_box.dart';

@immutable
final class ConsoleQuickAction {
  const ConsoleQuickAction({
    required this.id,
    required this.label,
    required this.icon,
    required this.command,
  });

  final String id;
  final String label;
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
    ConsoleQuickAction(id: 'new-chat', label: 'New Chat with Ino', icon: 'messages-square', command: '/new'),
    ConsoleQuickAction(id: 'settings', label: 'Open Settings', icon: 'sliders', command: '/open settings'),
    ConsoleQuickAction(id: 'ai', label: 'AI & Smart Routing', icon: 'sparkles', command: '/open settings/ai'),
    ConsoleQuickAction(id: 'marketplace', label: 'Open Marketplace', icon: 'store', command: '/open marketplace'),
    ConsoleQuickAction(id: 'gridcraft', label: 'Open GridCraft', icon: 'table', command: '/open gridcraft'),
  ];

  final TextEditingController _controller = TextEditingController();
  String _query = '';

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  void _submit(String raw) {
    final text = raw.trim();
    if (text.isEmpty) return;
    _controller.clear();
    setState(() => _query = '');
    widget.onSubmit(text);
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final filtered = _query.isEmpty
        ? _quickActions
        : _quickActions
            .where((a) => a.label.toLowerCase().contains(_query.toLowerCase()))
            .toList();

    return Focus(
      onKeyEvent: (_, event) {
        if (event is KeyDownEvent &&
            event.logicalKey == LogicalKeyboardKey.escape) {
          widget.onDismiss();
          return KeyEventResult.handled;
        }
        return KeyEventResult.ignored;
      },
      child: ColoredBox(
        color: t.colors.surface,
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
                    const IcGlyph(kind: IcGlyphKind.inoCompanion, size: 22),
                    Expanded(child: Text('IntoChat Console', style: t.type.h3)),
                    IcIconButton(
                      icon: 'x',
                      tooltip: 'Close',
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
                  placeholder: 'Ask Ino or run a command…',
                  onChanged: (v) => setState(() => _query = v),
                  onSubmitted: _submit,
                ),
                Expanded(
                  child: ListView(
                    children: [
                      for (final action in filtered)
                        NakedButton(
                          onPressed: () => _submit(action.command),
                          builder: (_, state, _) => Container(
                            padding: EdgeInsets.symmetric(
                              horizontal: t.space.p10,
                              vertical: t.space.p8,
                            ),
                            decoration: BoxDecoration(
                              color: state.isHovered
                                  ? t.colors.recessed
                                  : const Color(0x00000000),
                              borderRadius: BorderRadius.circular(t.radii.button),
                            ),
                            child: Row(
                              spacing: t.space.p10,
                              children: [
                                IcIcon(name: action.icon, size: 15, color: t.colors.accent),
                                Expanded(child: Text(action.label, style: t.type.controlLabel)),
                                Text(action.command, style: t.type.monoSmall),
                              ],
                            ),
                          ),
                        ),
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
