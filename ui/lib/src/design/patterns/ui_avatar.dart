import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter/widgets.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_shadows.dart';
import '../../theme/mix/ui_theme.dart';

/// Person avatar on `surfaceInk` with `onInk` initials and an optional Lucide
/// status icon badge (never a colour dot, `DESIGN.md §1.6 & §15.7`).
class UiAvatar extends StatelessWidget {
  const UiAvatar({
    super.key,
    required this.name,
    this.imageUrl,
    this.size = 36,
    this.statusIcon,
    this.statusColor,
    this.statusLabel,
  });

  final String name;
  final String? imageUrl;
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

  static Uint8List? _tryDecodeDataImage(String? raw) {
    if (raw == null || !raw.startsWith('data:image/')) return null;
    final comma = raw.indexOf(',');
    if (comma <= 0 || comma >= raw.length - 1) return null;
    final meta = raw.substring(0, comma);
    if (!meta.contains(';base64')) return null;
    try {
      return base64Decode(raw.substring(comma + 1));
    } catch (_) {
      return null;
    }
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final double fontSize = size >= 36 ? 13 : (size >= 28 ? 12 : 11.5);
    final initialsText = Text(
      initialsOf(name),
      style: UiType.textStyle(
        fontSize,
        weight: FontWeight.w600,
        color: c.onInk,
      ),
    );
    final trimmedUrl = imageUrl?.trim();
    final dataBytes = _tryDecodeDataImage(trimmedUrl);
    final hasPhoto = trimmedUrl != null && trimmedUrl.isNotEmpty;
    final circle = Container(
      width: size,
      height: size,
      alignment: Alignment.center,
      clipBehavior: Clip.antiAlias,
      decoration: BoxDecoration(
        color: c.surfaceInk,
        shape: BoxShape.circle,
        border: c.isDark ? Border.all(color: c.borderHairline) : null,
      ),
      child: dataBytes != null
          ? Image.memory(
              dataBytes,
              width: size,
              height: size,
              fit: BoxFit.cover,
              errorBuilder: (_, _, _) => initialsText,
            )
          : (hasPhoto
                ? Image.network(
                    trimmedUrl,
                    width: size,
                    height: size,
                    fit: BoxFit.cover,
                    errorBuilder: (_, _, _) => initialsText,
                  )
                : initialsText),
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
