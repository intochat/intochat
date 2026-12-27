import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcNumberBox extends StatefulWidget {
  const IcNumberBox({
    super.key,
    this.label,
    required this.value,
    this.min,
    this.max,
    this.step = 1,
    this.unit,
    this.onChanged,
  });

  final String? label;
  final String? unit;
  final num value;
  final num step;
  final num? min;
  final num? max;
  final ValueChanged<num>? onChanged;

  @override
  State<IcNumberBox> createState() => _IcNumberBoxState();
}

final class _IcNumberBoxState extends State<IcNumberBox> {
  bool _focused = false;

  void _bump(num delta) {
    if (widget.onChanged == null) return;
    var next = widget.value + delta;
    if (widget.min != null && next < widget.min!) next = widget.min!;
    if (widget.max != null && next > widget.max!) next = widget.max!;
    widget.onChanged!(next);
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final canDec =
        widget.onChanged != null &&
        (widget.min == null || widget.value > widget.min!);
    final canInc =
        widget.onChanged != null &&
        (widget.max == null || widget.value < widget.max!);
    final display = widget.unit != null && widget.unit!.isNotEmpty
        ? '${widget.value} ${widget.unit}'
        : '${widget.value}';

    Widget btn(String icon, bool enabled, VoidCallback onTap) => NakedButton(
      enabled: enabled,
      onPressed: enabled ? onTap : null,
      builder: (_, state, _) => Container(
        width: 30,
        height: 30,
        alignment: Alignment.center,
        decoration: BoxDecoration(
          color: state.isHovered && enabled
              ? t.colors.overlayHover
              : const Color(0x00000000),
          borderRadius: BorderRadius.circular(t.radii.sm),
        ),
        child: IcIcon(
          name: icon,
          size: 13,
          color: !enabled
              ? t.colors.inkSubtle
              : state.isHovered
              ? t.colors.ink
              : t.colors.inkMuted,
        ),
      ),
    );

    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.start,
      spacing: t.space.p6,
      children: [
        if (widget.label != null && widget.label!.isNotEmpty)
          Text(
            widget.label!,
            style: t.type.caption.copyWith(color: t.colors.ink),
          ),
        Focus(
          canRequestFocus: false,
          onFocusChange: (f) => setState(() => _focused = f),
          child: AnimatedContainer(
            duration: t.motion.micro,
            height: 32,
            padding: const EdgeInsets.symmetric(horizontal: 2),
            decoration: BoxDecoration(
              color: t.colors.surface,
              borderRadius: BorderRadius.circular(t.radii.input),
              border: Border.all(
                color: _focused ? t.colors.accent : t.colors.borderStrong,
                width: _focused ? 1.5 : 1.0,
              ),
              boxShadow: _focused ? t.focusRing : const [],
            ),
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                btn('minus', canDec, () => _bump(-widget.step)),
                Padding(
                  padding: EdgeInsets.symmetric(horizontal: t.space.p10),
                  child: Text(display, style: t.type.codeInline),
                ),
                btn('plus', canInc, () => _bump(widget.step)),
              ],
            ),
          ),
        ),
      ],
    );
  }
}
