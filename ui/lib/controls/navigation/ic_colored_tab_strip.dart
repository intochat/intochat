import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/models/ui_models.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

Color _parseTabColor(IcPalette palette, String? hex, Color fallback) {
  if (hex == null || hex.isEmpty) return fallback;
  final raw = hex.trim().toLowerCase();
  if (!raw.startsWith('#')) return palette.resolveAccent(raw);
  final clean = raw.replaceFirst('#', '');
  if (clean.length == 6) {
    final v = int.tryParse('FF$clean', radix: 16);
    if (v != null) return Color(v);
  } else if (clean.length == 8) {
    final v = int.tryParse(clean, radix: 16);
    if (v != null) return Color(v);
  }
  return fallback;
}

/// TabView / ColoredTabStrip with optional close, rename & add actions (UI Kit V8 Page 07a).
final class IcColoredTabStrip extends StatefulWidget {
  const IcColoredTabStrip({
    super.key,
    required this.tabs,
    required this.onSelect,
    this.onRename,
    this.onClose,
    this.onAdd,
  });

  final List<ColoredTabUiModel> tabs;
  final ValueChanged<String> onSelect;
  final ValueChanged<String>? onRename;
  final ValueChanged<String>? onClose;
  final VoidCallback? onAdd;

  @override
  State<IcColoredTabStrip> createState() => _IcColoredTabStripState();
}

final class _IcColoredTabStripState extends State<IcColoredTabStrip> {
  String? _editingId;
  final _editController = TextEditingController();
  final _editFocus = FocusNode();

  @override
  void dispose() {
    _editController.dispose();
    _editFocus.dispose();
    super.dispose();
  }

  void _startRename(ColoredTabUiModel tab) {
    if (widget.onRename == null || !tab.renameable) return;
    setState(() {
      _editingId = tab.id;
      _editController.text = tab.label;
    });
    _editFocus.requestFocus();
  }

  void _commitRename(String tabId) {
    final next = _editController.text.trim();
    setState(() => _editingId = null);
    if (next.isNotEmpty) {
      widget.onRename?.call('$tabId|$next');
    }
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: const EdgeInsets.all(3),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.md),
        border: Border.all(color: t.colors.border),
      ),
      child: Wrap(
        spacing: t.space.p4,
        runSpacing: t.space.p4,
        crossAxisAlignment: WrapCrossAlignment.center,
        children: [
          for (final tab in widget.tabs)
            GestureDetector(
              onDoubleTap: () => _startRename(tab),
              child: NakedButton(
                onPressed: () => widget.onSelect(tab.id),
                builder: (_, state, _) {
                  final dot = _parseTabColor(
                    t.colors,
                    tab.colorHex,
                    t.colors.accent,
                  );
                  return Container(
                    padding: EdgeInsets.symmetric(
                      horizontal: t.space.p10,
                      vertical: t.space.p6,
                    ),
                    decoration: BoxDecoration(
                      color: tab.selected
                          ? t.colors.surface
                          : state.isHovered
                          ? t.colors.overlayHover
                          : const Color(0x00000000),
                      borderRadius: BorderRadius.circular(t.radii.md),
                      border: tab.selected ? Border.all(color: dot) : null,
                      boxShadow: state.isFocused ? t.focusRing : const [],
                    ),
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      spacing: 6,
                      children: [
                        Container(
                          width: 7,
                          height: 7,
                          decoration: BoxDecoration(
                            color: dot,
                            shape: BoxShape.circle,
                          ),
                        ),
                        if (_editingId == tab.id)
                          SizedBox(
                            width: 96,
                            child: CallbackShortcuts(
                              bindings: {
                                const SingleActivator(
                                  LogicalKeyboardKey.escape,
                                ): () =>
                                    setState(() => _editingId = null),
                              },
                              child: EditableText(
                                controller: _editController,
                                focusNode: _editFocus,
                                style: t.type.caption.copyWith(
                                  fontWeight: FontWeight.w600,
                                  color: t.colors.ink,
                                ),
                                cursorColor: t.colors.accent,
                                backgroundCursorColor: t.colors.border,
                                onSubmitted: (_) => _commitRename(tab.id),
                              ),
                            ),
                          )
                        else
                          Text(
                            tab.label,
                            style: t.type.caption.copyWith(
                              fontWeight: tab.selected
                                  ? FontWeight.w600
                                  : FontWeight.w500,
                              color: tab.selected ? dot : t.colors.inkSecondary,
                            ),
                          ),
                        if (tab.selected && widget.onClose != null)
                          NakedButton(
                            onPressed: () => widget.onClose!(tab.id),
                            builder: (_, closeState, _) => IcIcon(
                              name: 'x',
                              size: 11,
                              color: closeState.isHovered ? t.colors.ink : dot,
                            ),
                          ),
                      ],
                    ),
                  );
                },
              ),
            ),
          if (widget.onAdd != null)
            NakedButton(
              onPressed: widget.onAdd,
              builder: (_, state, _) => Container(
                width: 24,
                height: 24,
                alignment: Alignment.center,
                decoration: BoxDecoration(
                  color: state.isHovered
                      ? t.colors.overlayHover
                      : const Color(0x00000000),
                  borderRadius: BorderRadius.circular(t.radii.sm),
                  boxShadow: state.isFocused ? t.focusRing : const [],
                ),
                child: IcIcon(
                  name: 'plus',
                  size: 13,
                  color: state.isHovered ? t.colors.ink : t.colors.inkMuted,
                ),
              ),
            ),
        ],
      ),
    );
  }
}
