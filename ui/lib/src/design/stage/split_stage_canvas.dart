import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../theme/tokens/ui_type.dart';

/// 60% Collaborative Split-Stage Canvas (`DESIGN.md` §13.4):
/// sits beside the active conversation (`40%` chat / `60%` live stage) on flat
/// `surfaceCard` with a `1px borderHairline` divider, `52px` header, `@agent`
/// co-presence indicator, and Pop-Out / Close actions.
class SplitStageCanvas extends StatelessWidget {
  const SplitStageCanvas({
    super.key,
    required this.chatPane,
    this.stagePane,
    this.documentTitle,
    this.activeAgentHandle,
    this.presenceActors = const <String>[],
    this.onPopOut,
    this.onClose,
  });

  final Widget chatPane;
  final Widget? stagePane;
  final String? documentTitle;
  final String? activeAgentHandle;
  final List<String> presenceActors;
  final VoidCallback? onPopOut;
  final VoidCallback? onClose;

  @override
  Widget build(BuildContext context) {
    final stage = stagePane;
    if (stage == null) return chatPane;

    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);

    return Row(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Expanded(flex: 40, child: chatPane),
        Container(width: 1, color: c.borderHairline),
        Expanded(
          flex: 60,
          child: ColoredBox(
            key: const ValueKey('split-stage-canvas'),
            color: c.surfaceCard,
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Container(
                  height: 52,
                  padding: const EdgeInsets.symmetric(horizontal: 14),
                  decoration: BoxDecoration(
                    color: c.surfaceSunk,
                    border: Border(
                      bottom: BorderSide(color: c.borderHairline, width: 1),
                    ),
                  ),
                  child: Row(
                    children: [
                      Icon(LucideIcons.layers, size: 16, color: c.textStrong),
                      const SizedBox(width: 8),
                      Expanded(
                        child: Text(
                          documentTitle ?? 'Live Stage',
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: UiType.textStyle(
                            15,
                            weight: FontWeight.w600,
                            color: c.textStrong,
                          ),
                        ),
                      ),
                      if (activeAgentHandle != null &&
                          activeAgentHandle!.isNotEmpty) ...[
                        Container(
                          key: const ValueKey('split-stage-agent-chip'),
                          padding: const EdgeInsets.symmetric(
                            horizontal: 8,
                            vertical: 4,
                          ),
                          decoration: BoxDecoration(
                            color: c.surfaceCard,
                            borderRadius: BorderRadius.circular(tokens.pill),
                            border: Border.all(
                              color: c.borderHairline,
                              width: 1,
                            ),
                          ),
                          child: Row(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              Icon(
                                LucideIcons.pencil,
                                size: 12,
                                color: c.accent,
                              ),
                              const SizedBox(width: 5),
                              Text(
                                '$activeAgentHandle editing',
                                style: UiType.textStyle(
                                  12,
                                  weight: FontWeight.w500,
                                  color: c.textStrong,
                                ),
                              ),
                            ],
                          ),
                        ),
                        const SizedBox(width: 8),
                      ],
                      if (onPopOut != null)
                        IconButton(
                          key: const ValueKey('split-stage-popout'),
                          tooltip: 'Open in window',
                          icon: Icon(
                            LucideIcons.externalLink,
                            size: 16,
                            color: c.muted,
                          ),
                          onPressed: onPopOut,
                        ),
                      if (onClose != null)
                        IconButton(
                          key: const ValueKey('split-stage-close'),
                          tooltip: 'Close stage',
                          icon: Icon(LucideIcons.x, size: 16, color: c.muted),
                          onPressed: onClose,
                        ),
                    ],
                  ),
                ),
                Expanded(child: stage),
              ],
            ),
          ),
        ),
      ],
    );
  }
}
