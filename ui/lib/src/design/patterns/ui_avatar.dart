import 'package:flutter/widgets.dart';

import '../../theme/ui_colors.dart';
import '../../theme/ui_shadows.dart';
import '../../theme/ui_theme.dart';

/// Person avatar on `surfaceInk` with `onInk` initials and an optional Lucide
/// status icon badge (never a colour dot, `DESIGN.md §1.6 & §15.7`).
class UiAvatar extends StatelessWidget {
  const UiAvatar({
    super.key,
    required this.name,
    this.size = 36,
    this.statusIcon,
    this.statusColor,
    this.statusLabel,
  });

  final String name;
  final double size;
  final IconData? statusIcon;
  final Color? statusColor;
  final String? statusLabel;

  static String initialsOf(String raw) {
    final cleaned = raw.trim().replaceFirst(RegExp(r'^@+'), '');
    if (cleaned.isEmpty) return '?';
    final parts = cleaned
        .split(RegExp(r'[\s._-]+'))
        .where((p) => p.isNotEmpty)
        .toList();
    if (parts.isEmpty) return '?';
    if (parts.length == 1) {
      final word = parts.first;
      return word.length >= 2
          ? word.substring(0, 2).toUpperCase()
          : word.toUpperCase();
    }
    return '${parts.first[0]}${parts.last[0]}'.toUpperCase();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final double fontSize = size >= 36 ? 13 : (size >= 28 ? 12 : 11.5);
    final circle = Container(
      width: size,
      height: size,
      alignment: Alignment.center,
      decoration: BoxDecoration(
        color: c.surfaceInk,
        shape: BoxShape.circle,
        border: c.isDark ? Border.all(color: c.borderHairline) : null,
      ),
      child: Text(
        initialsOf(name),
        style: UiType.textStyle(
          fontSize,
          weight: FontWeight.w600,
          color: c.onInk,
        ),
      ),
    );

    if (statusIcon == null) {
      return Semantics(label: name, child: circle);
    }

    final double badgeSize = size >= 36 ? 16 : 14;
    return Semantics(
      label: statusLabel == null ? name : '$name, $statusLabel',
      child: SizedBox(
        width: size,
        height: size,
        child: Stack(
          clipBehavior: Clip.none,
          children: [
            circle,
            Positioned(
              right: -2,
              bottom: -2,
              child: Container(
                width: badgeSize,
                height: badgeSize,
                alignment: Alignment.center,
                decoration: BoxDecoration(
                  color: c.surfaceCard,
                  shape: BoxShape.circle,
                  border: Border.all(color: c.borderHairline),
                  boxShadow: UiShadows.sm(c),
                ),
                child: Icon(
                  statusIcon,
                  size: badgeSize - 6,
                  color: statusColor ?? c.done,
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}
