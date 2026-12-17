import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../theme/tokens/ui_type.dart';
import '../actions/button.dart';
import 'badge.dart';

/// Composite secret vault custody prompt (`FigCraft` `Security/VaultCustodyPrompt`)
/// pairing PIN-vault lock status, masked secret slot (`secret://••••••••`),
/// Seal CTA, and HTTP 428 / unlock prompt.
final class UiVaultCustodyPrompt extends StatelessWidget {
  const UiVaultCustodyPrompt({
    super.key,
    required this.title,
    required this.description,
    this.secretName,
    this.isUnlocked = false,
    this.sealLabel = 'Seal in vault',
    this.onSeal,
    this.onClaimPin,
    this.busy = false,
    this.errorMessage,
  });

  final String title;
  final String description;
  final String? secretName;
  final bool isUnlocked;
  final String sealLabel;
  final VoidCallback? onSeal;
  final VoidCallback? onClaimPin;
  final bool busy;
  final String? errorMessage;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final cleanSecret = secretName?.trim();
    final hasSecret = cleanSecret != null && cleanSecret.isNotEmpty;
    final cleanError = errorMessage?.trim();

    return Container(
      padding: EdgeInsets.all(tokens.cardPad),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(tokens.card),
        border: Border.all(color: c.borderHairline),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Expanded(
                child: Text(
                  title,
                  style: UiType.textStyle(
                    15,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
              ),
              const SizedBox(width: 8),
              UiBadge(
                label: isUnlocked ? 'PIN vault unlocked' : 'PIN vault sealed',
                tone: isUnlocked ? UiBadgeTone.success : UiBadgeTone.accent,
                icon: isUnlocked ? LucideIcons.lockOpen : LucideIcons.lock,
                statusBadge: true,
              ),
            ],
          ),
          if (description.trim().isNotEmpty) ...[
            const SizedBox(height: 6),
            Text(
              description,
              style: UiType.textStyle(13.5, color: c.textMuted, height: 1.4),
            ),
          ],
          if (hasSecret) ...[
            const SizedBox(height: 12),
            Wrap(
              spacing: 8,
              runSpacing: 6,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                UiBadge(
                  label: cleanSecret,
                  tone: UiBadgeTone.neutral,
                  icon: LucideIcons.keyRound,
                ),
                Text(
                  'secret://••••••••',
                  style: UiType.codeStyle(12.5, color: c.textMuted),
                ),
              ],
            ),
          ],
          if (cleanError != null && cleanError.isNotEmpty) ...[
            const SizedBox(height: 10),
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
              decoration: BoxDecoration(
                color: c.errorBg,
                borderRadius: BorderRadius.circular(tokens.sm),
                border: Border.all(color: c.error.withValues(alpha: 0.35)),
              ),
              child: Row(
                children: [
                  Icon(LucideIcons.triangleAlert, size: 14, color: c.error),
                  const SizedBox(width: 8),
                  Expanded(
                    child: Text(
                      cleanError,
                      style: UiType.textStyle(12.5, color: c.textStrong),
                    ),
                  ),
                ],
              ),
            ),
          ],
          if (onSeal != null || (!isUnlocked && onClaimPin != null)) ...[
            const SizedBox(height: 14),
            Wrap(
              spacing: 8,
              runSpacing: 8,
              children: [
                if (onSeal != null)
                  UiMixButton.preset(
                    label: sealLabel,
                    iconData: LucideIcons.keyRound,
                    style: UiMixButtonStyle.primary,
                    compact: true,
                    loading: busy,
                    allowEllipsis: false,
                    onPressed: busy ? null : onSeal,
                  ),
                if (!isUnlocked && onClaimPin != null)
                  UiMixButton.preset(
                    label: 'Unlock PIN vault',
                    iconData: LucideIcons.lockOpen,
                    style: UiMixButtonStyle.soft,
                    compact: true,
                    allowEllipsis: false,
                    onPressed: onClaimPin,
                  ),
              ],
            ),
          ],
        ],
      ),
    );
  }
}
