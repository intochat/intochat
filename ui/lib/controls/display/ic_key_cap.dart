import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcKeyCap extends StatelessWidget {
  const IcKeyCap({
    super.key,
    required this.label,
    this.keys,
    this.flat = false,
  });

  final String label;
  final List<String>? keys;
  final bool flat;

  Widget _cap(IcThemeData t, String text) => Container(
    padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 2),
    decoration: BoxDecoration(
      color: t.brightness == Brightness.dark
          ? t.colors.surfaceElevated
          : t.colors.surface,
      borderRadius: BorderRadius.circular(t.radii.keyCap),
      border: Border.all(color: t.colors.borderStrong),
      boxShadow: flat
          ? const []
          : [BoxShadow(color: t.colors.border, offset: const Offset(0, 1))],
    ),
    child: Text(text, style: t.type.keyCap.copyWith(color: t.colors.ink)),
  );

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final chord = keys;
    if (chord == null || chord.isEmpty) {
      return _cap(t, label);
    }
    return Row(
      mainAxisSize: MainAxisSize.min,
      spacing: 4,
      children: [
        for (var i = 0; i < chord.length; i++) ...[
          if (i > 0)
            Text('+', style: t.type.caption.copyWith(color: t.colors.inkMuted)),
          _cap(t, chord[i]),
        ],
      ],
    );
  }
}
