import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import 'package:intochat_os_flutter_shell/src/chat/patterns/patterns.dart';

import '../theme/colors/ui_colors.dart';
import '../theme/tokens/ui_tokens.dart';
import 'chat_helpers.dart';

Widget threadLeading(WireAvatarKind kind, String title) => switch (kind) {
  WireAvatarKind.agent => const UiInoTile(size: 28),
  WireAvatarKind.room ||
  WireAvatarKind.squad => const _Glyph(icon: LucideIcons.hash),
  WireAvatarKind.person => UiAvatar(name: title, size: 28),
};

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
