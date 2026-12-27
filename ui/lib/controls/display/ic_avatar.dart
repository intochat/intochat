import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Circular user avatar with semantic ring & initials fallback (UI Kit V8 Page 06a).
final class IcPersonPicture extends StatelessWidget {
  const IcPersonPicture({
    super.key,
    this.initials,
    this.name,
    this.image,
    this.size = 32,
    this.tone = IcStatusTone.accent,
    this.ringColor,
    this.ringWidth = 1.0,
  });

  final String? initials;
  final String? name;
  final ImageProvider? image;
  final double size;
  final IcStatusTone tone;
  final Color? ringColor;
  final double ringWidth;

  String _resolveInitials() {
    if (initials != null && initials!.trim().isNotEmpty) {
      return initials!.trim().toUpperCase();
    }
    final parts = (name ?? '')
        .trim()
        .split(RegExp(r'\s+'))
        .where((p) => p.isNotEmpty)
        .toList();
    if (parts.isEmpty) return '?';
    if (parts.length == 1) {
      final w = parts.first;
      return w.substring(0, w.length >= 2 ? 2 : 1).toUpperCase();
    }
    return '${parts.first[0]}${parts.last[0]}'.toUpperCase();
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final (bg, fg, _) = t.colors.toneColors(tone);
    final borderColor =
        ringColor ?? (tone == IcStatusTone.neutral ? t.colors.border : fg);

    return Container(
      width: size,
      height: size,
      alignment: Alignment.center,
      decoration: BoxDecoration(
        color: bg,
        shape: BoxShape.circle,
        border: Border.all(color: borderColor, width: ringWidth),
      ),
      child: image != null
          ? ClipOval(
              child: Image(
                image: image!,
                width: size,
                height: size,
                fit: BoxFit.cover,
              ),
            )
          : Text(
              _resolveInitials(),
              style: t.type.bodyStrong.copyWith(
                fontSize: (size * 0.36).clamp(9.0, 18.0),
                color: t.colors.ink,
              ),
            ),
    );
  }
}

/// Compact avatar row with surface ring borders and +N overflow counter (UI Kit V8 Page 06a).
final class IcAvatarGroup extends StatelessWidget {
  const IcAvatarGroup({
    super.key,
    required this.avatars,
    this.maxVisible = 3,
    this.size = 28,
    this.overflowCount,
  });

  final List<IcPersonPicture> avatars;
  final int maxVisible;
  final double size;
  final int? overflowCount;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final shown = avatars.take(maxVisible).toList(growable: false);
    final extra = overflowCount ?? (avatars.length - shown.length);

    return Row(
      mainAxisSize: MainAxisSize.min,
      spacing: 4,
      children: [
        for (final av in shown)
          IcPersonPicture(
            initials: av.initials,
            name: av.name,
            image: av.image,
            size: size,
            tone: av.tone,
            ringColor: t.colors.surface,
            ringWidth: 2.0,
          ),
        if (extra > 0)
          Container(
            width: size,
            height: size,
            alignment: Alignment.center,
            decoration: BoxDecoration(
              color: t.colors.recessed,
              shape: BoxShape.circle,
              border: Border.all(color: t.colors.border),
            ),
            child: Text(
              '+$extra',
              style: t.type.keyCap.copyWith(
                fontSize: (size * 0.36).clamp(9.0, 14.0),
                color: t.colors.inkMuted,
              ),
            ),
          ),
      ],
    );
  }
}
