import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Dark-ink brand monogram squircle (UI Kit V8 Page 06a).
final class IcBrandAvatar extends StatelessWidget {
  const IcBrandAvatar({
    super.key,
    this.monogram = 'IC|',
    this.size = 32,
  });

  final String monogram;
  final double size;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      width: size,
      height: size,
      alignment: Alignment.center,
      decoration: BoxDecoration(
        color: t.colors.surfaceInk,
        borderRadius: BorderRadius.circular(size * 0.25),
        border: t.brightness == Brightness.dark
            ? Border.all(color: t.colors.border)
            : null,
      ),
      child: Text(
        monogram,
        style: t.type.bodyStrong.copyWith(
          fontSize: (size * 0.4).clamp(10.0, 18.0),
          color: t.colors.inkOnInk,
        ),
      ),
    );
  }
}
