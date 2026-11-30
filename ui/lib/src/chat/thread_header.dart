import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../theme/ui_colors.dart';
import '../theme/ui_theme.dart';
import '../theme/wire_node_values.dart';

/// A messenger thread's header: avatar, name and presence, then a call button
/// (only where the thread can be called) and the thread's "…" menu.
class ThreadHeaderBar extends StatelessWidget {
  const ThreadHeaderBar({
    super.key,
    required this.title,
    this.presence,
    this.avatarKind,
    this.onCall,
    this.inCall = false,
    this.menu,
  });

  final String title;
  final String? presence;
  final String? avatarKind;

  /// Starts (or ends) a voice call; null draws no call button.
  final VoidCallback? onCall;
  final bool inCall;
  final Widget? menu;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final presenceText = presence?.trim();
    final online = isOnlinePresence(presenceText);
    return Container(
      key: const ValueKey('thread-header'),
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 9),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        border: Border(bottom: BorderSide(color: c.borderHairline)),
      ),
      child: Row(
        children: [
          ThreadAvatar(
            title: title,
            kind: avatarKind,
            size: 36,
            online: online,
          ),
          const SizedBox(width: 10),
          Expanded(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  title,
                  key: const ValueKey('thread-header-title'),
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    14,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
                if (presenceText != null && presenceText.isNotEmpty)
                  Text(
                    presenceText,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      12,
                      color: online ? c.done : c.textMuted,
                    ),
                  ),
              ],
            ),
          ),
          if (onCall != null)
            Semantics(
              button: true,
              label: inCall ? 'End call with $title' : 'Call $title',
              child: ThreadHeaderIconButton(
                key: const ValueKey('thread-header-call'),
                icon: inCall ? LucideIcons.phoneOff : LucideIcons.phone,
                tooltip: inCall ? 'End call' : 'Call $title',
                filled: true,
                onTap: onCall,
              ),
            ),
          if (menu != null) ...[const SizedBox(width: 4), menu!],
        ],
      ),
    );
  }
}

/// A round 34px header button.
class ThreadHeaderIconButton extends StatelessWidget {
  const ThreadHeaderIconButton({
    super.key,
    required this.icon,
    required this.tooltip,
    this.onTap,
    this.filled = false,
    this.active = false,
  });

  final IconData icon;
  final String tooltip;
  final VoidCallback? onTap;
  final bool filled;
  final bool active;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final background = filled
        ? c.accentTint
        : active
        ? c.surfaceSunk
        : Colors.transparent;
    return Tooltip(
      message: tooltip,
      child: Material(
        color: background,
        shape: const CircleBorder(),
        child: InkWell(
          customBorder: const CircleBorder(),
          onTap: onTap,
          child: SizedBox(
            width: 34,
            height: 34,
            child: Icon(icon, size: 18, color: filled ? c.accent : c.textMuted),
          ),
        ),
      ),
    );
  }
}

/// A round avatar: Ino and agents get the gradient mark, people their
/// initials, rooms a hash.
class ThreadAvatar extends StatelessWidget {
  const ThreadAvatar({
    super.key,
    required this.title,
    this.kind,
    this.size = 42,
    this.online = false,
  });

  final String title;
  final String? kind;
  final double size;
  final bool online;

  // The first letters of the first and last words (one letter for one word).
  static String initialsOf(String name) {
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
    final avatar = parseAvatarKind(kind);
    final isAgent = avatar == WireAvatarKind.agent;
    final isRoom =
        avatar == WireAvatarKind.room || avatar == WireAvatarKind.squad;
    final label = isRoom ? '#' : initialsOf(title);
    final palette = <Color>[
      const Color(0xFF0D9488),
      const Color(0xFFD97706),
      const Color(0xFFE11D48),
      const Color(0xFF6366F1),
      const Color(0xFF10B981),
    ];
    final solid = palette[title.hashCode.abs() % palette.length];
    return SizedBox(
      width: size,
      height: size,
      child: Stack(
        clipBehavior: Clip.none,
        children: [
          Container(
            width: size,
            height: size,
            decoration: BoxDecoration(
              shape: BoxShape.circle,
              color: isAgent ? null : solid,
              gradient: isAgent
                  ? const LinearGradient(
                      begin: Alignment.topLeft,
                      end: Alignment.bottomRight,
                      colors: [Color(0xFF4B7DFF), Color(0xFF8B5CF6)],
                    )
                  : null,
            ),
            alignment: Alignment.center,
            child: Text(
              label,
              style: UiType.textStyle(
                size * 0.36,
                weight: FontWeight.w600,
                color: Colors.white,
              ),
            ),
          ),
          if (online)
            Positioned(
              right: 0,
              bottom: 0,
              child: Container(
                width: size * 0.27,
                height: size * 0.27,
                decoration: BoxDecoration(
                  color: c.done,
                  shape: BoxShape.circle,
                  border: Border.all(color: c.surfaceCard, width: 2),
                ),
              ),
            ),
        ],
      ),
    );
  }
}
