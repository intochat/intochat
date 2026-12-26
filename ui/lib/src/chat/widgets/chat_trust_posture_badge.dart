import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';

/// Displays the 5-mode trust posture badge (`OwnerTrusted` vs
/// `CrossBrainShared · E2EE`) and optional `@Ino · Room only` chip.
class ChatTrustPostureBadge extends StatelessWidget {
  const ChatTrustPostureBadge({
    super.key,
    this.trustPosture,
    this.isInoThread = false,
    this.showInoRoomOnlyChip = false,
    this.compact = false,
  });

  final String? trustPosture;
  final bool isInoThread;
  final bool showInoRoomOnlyChip;
  final bool compact;

  static const _ownerTrustValues = <String>{
    'OwnerTrusted',
    'ownertrusted',
    'owner_trusted',
    'Owner',
    'owner',
  };

  bool get _isOwnerTrusted {
    final trimmed = trustPosture?.trim();
    if (trimmed == null || trimmed.isEmpty) {
      return isInoThread;
    }
    return _ownerTrustValues.contains(trimmed);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final owner = _isOwnerTrusted;
    final fg = owner ? c.done : c.accent;
    final bg = owner ? c.doneBg : c.accentTint;
    final label = owner
        ? (compact ? 'Owner' : 'OwnerTrusted')
        : (compact ? 'E2EE' : 'CrossBrainShared · E2EE');

    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        Container(
          key: const ValueKey('chat-trust-posture-badge'),
          padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
          decoration: BoxDecoration(
            color: bg,
            borderRadius: BorderRadius.circular(UiRadius.pill),
            border: Border.all(color: fg.withValues(alpha: 0.35)),
          ),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(
                owner ? LucideIcons.shieldCheck : LucideIcons.lock,
                size: 12,
                color: fg,
              ),
              const SizedBox(width: 4),
              Text(
                label,
                style: UiType.textStyle(11, weight: FontWeight.w600, color: fg),
              ),
            ],
          ),
        ),
        if (!owner && showInoRoomOnlyChip) ...[
          const SizedBox(width: 6),
          Container(
            key: const ValueKey('chat-ino-room-only-badge'),
            padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
            decoration: BoxDecoration(
              color: c.surfaceSunk,
              borderRadius: BorderRadius.circular(UiRadius.pill),
              border: Border.all(color: c.borderHairline),
            ),
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                Icon(LucideIcons.sparkles, size: 11, color: c.textMuted),
                const SizedBox(width: 4),
                Text(
                  '@Ino · Room only',
                  style: UiType.textStyle(
                    11,
                    weight: FontWeight.w500,
                    color: c.textMuted,
                  ),
                ),
              ],
            ),
          ),
        ],
      ],
    );
  }
}
