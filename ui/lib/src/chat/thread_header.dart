import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../design/patterns/patterns.dart';
import '../theme/ui_colors.dart';
import '../theme/ui_theme.dart';
import '../theme/ui_tokens.dart';
import '../theme/wire_node_values.dart';

/// The face a thread header shows: the Ino tile for agents, initials for a
/// person, a hash for rooms and squads (no coloured discs, no status dots).
Widget threadLeading(WireAvatarKind kind, String title) => switch (kind) {
  WireAvatarKind.agent => const UiInoTile(size: 28),
  WireAvatarKind.room ||
  WireAvatarKind.squad => const _Glyph(icon: LucideIcons.hash),
  WireAvatarKind.person => _Initials(title: title),
};

/// The icon beside a presence word ("online", "end-to-end encrypted").
IconData? presenceIcon(String? presence) => isOnlinePresence(presence)
    ? LucideIcons.circleCheck
    : (presence == null || presence.trim().isEmpty ? null : LucideIcons.lock);

class _Glyph extends StatelessWidget {
  const _Glyph({required this.icon});

  final IconData icon;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      width: 28,
      height: 28,
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        borderRadius: BorderRadius.circular(UiRadius.sm),
      ),
      child: Icon(icon, size: 15, color: c.textMuted),
    );
  }
}

class _Initials extends StatelessWidget {
  const _Initials({required this.title});

  final String title;

  // The first letters of the first and last words (one letter for one word).
  static String of(String name) {
    final words = <String>[];
    final current = StringBuffer();
    for (final rune in name.runes) {
      final ch = String.fromCharCode(rune);
      if (ch.trim().isEmpty || rune == 0x40 /* @ */ ) {
        if (current.isNotEmpty) words.add(current.toString());
        current.clear();
      } else {
        current.write(ch);
      }
    }
    if (current.isNotEmpty) words.add(current.toString());
    if (words.isEmpty) return '?';
    if (words.length == 1) return words.first.substring(0, 1).toUpperCase();
    return (words.first.substring(0, 1) + words.last.substring(0, 1))
        .toUpperCase();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      width: 28,
      height: 28,
      alignment: Alignment.center,
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        shape: BoxShape.circle,
        border: Border.all(color: c.borderHairline),
      ),
      child: Text(
        of(title),
        style: UiType.textStyle(
          12,
          weight: FontWeight.w600,
          color: c.textStrong,
        ),
      ),
    );
  }
}
