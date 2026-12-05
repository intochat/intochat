import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/ui_colors.dart';
import '../../theme/ui_shadows.dart';
import '../../theme/ui_theme.dart';
import '../../theme/ui_tokens.dart';

/// Compact Warm Ink & Paper active-call pill (`DESIGN.md §13.5`).
/// Renders on `surfaceInk` with `onInk` text, a `radio` Lucide icon in `done`,
/// optional tabular elapsed timer, and Mute / Expand / Hang-up buttons.
class UiCallPill extends StatelessWidget {
  const UiCallPill({
    super.key,
    required this.title,
    this.durationLabel,
    required this.micEnabled,
    required this.onToggleMic,
    required this.onExpand,
    required this.onHangUp,
  });

  final String title;
  final String? durationLabel;
  final bool micEnabled;
  final VoidCallback onToggleMic;
  final VoidCallback onExpand;
  final VoidCallback onHangUp;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final duration = durationLabel?.trim();
    return Material(
      color: UiColors.transparent,
      child: Container(
        decoration: BoxDecoration(
          color: c.surfaceInk,
          borderRadius: BorderRadius.circular(UiRadius.pill),
          border: Border.all(color: c.borderHairline),
          boxShadow: UiShadows.lg(c),
        ),
        child: InkWell(
          onTap: onExpand,
          borderRadius: BorderRadius.circular(UiRadius.pill),
          child: Padding(
            padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 6),
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                Icon(LucideIcons.radio, color: c.done, size: 16),
                const SizedBox(width: 8),
                ConstrainedBox(
                  constraints: const BoxConstraints(maxWidth: 160),
                  child: Text(
                    title,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      13,
                      weight: FontWeight.w600,
                      color: c.onInk,
                    ),
                  ),
                ),
                if (duration != null && duration.isNotEmpty) ...[
                  const SizedBox(width: 8),
                  Text(
                    duration,
                    style: UiType.tabularStyle(
                      12,
                      weight: FontWeight.w500,
                      color: c.textMuted,
                    ),
                  ),
                ],
                const SizedBox(width: 8),
                IconButton(
                  tooltip: micEnabled ? 'Mute microphone' : 'Unmute microphone',
                  icon: Icon(
                    micEnabled ? LucideIcons.mic : LucideIcons.micOff,
                    color: micEnabled ? c.onInk : c.error,
                    size: 16,
                  ),
                  onPressed: onToggleMic,
                  visualDensity: VisualDensity.compact,
                ),
                IconButton(
                  tooltip: 'Expand call',
                  icon: Icon(
                    LucideIcons.maximize2,
                    color: c.onInk,
                    size: 16,
                  ),
                  onPressed: onExpand,
                  visualDensity: VisualDensity.compact,
                ),
                IconButton(
                  tooltip: 'End call',
                  icon: Icon(
                    LucideIcons.phoneOff,
                    color: c.error,
                    size: 16,
                  ),
                  onPressed: onHangUp,
                  visualDensity: VisualDensity.compact,
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
