import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_brand_avatar.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// User & Assistant chat message bubble (UI Kit V8 Page 08).
final class IcChatBubble extends StatelessWidget {
  const IcChatBubble({
    super.key,
    this.message,
    this.child,
    this.isUser = false,
    this.avatar,
  });

  final String? message;
  final Widget? child;
  final bool isUser;
  final Widget? avatar;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final content =
        child ??
        Text(
          message ?? '',
          style: t.type.body.copyWith(fontSize: 13, color: t.colors.ink),
        );

    if (isUser) {
      return Align(
        alignment: Alignment.centerRight,
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
          decoration: BoxDecoration(
            color: t.colors.accentSoft,
            borderRadius: BorderRadius.circular(t.radii.card),
            border: Border.all(color: t.colors.accent),
          ),
          child: content,
        ),
      );
    }

    return Row(
      crossAxisAlignment: CrossAxisAlignment.start,
      spacing: t.space.p8,
      children: [
        avatar ?? const IcBrandAvatar(size: 26),
        Expanded(
          child: Container(
            padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
            decoration: BoxDecoration(
              color: t.colors.recessed,
              borderRadius: BorderRadius.circular(t.radii.card),
              border: Border.all(color: t.colors.border),
            ),
            child: content,
          ),
        ),
      ],
    );
  }
}
