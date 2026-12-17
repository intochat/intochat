import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'spaces_controller.dart';

/// 64 px far-left IntoChat Space Rail:
/// - **My Brain** DMs/`@Ino` home pill (with unread badge)
/// - Space avatars with unread / `@mention` badges + active voice indicator
/// - `+` Create / Join Space action button
class SpaceRail extends StatelessWidget {
  const SpaceRail({
    super.key,
    required this.controller,
    required this.onCreateOrJoinSpace,
    this.myBrainUnreadCount = 0,
  });

  static const double width = 64;

  final SpacesController controller;
  final VoidCallback onCreateOrJoinSpace;
  final int myBrainUnreadCount;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final isHome = controller.isMyBrainMode;

    return Container(
      key: const ValueKey('space-rail'),
      width: width,
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        border: Border(right: BorderSide(color: c.borderHairline)),
      ),
      child: Column(
        children: [
          SizedBox(height: tokens.p10),
          _RailPill(
            key: const ValueKey('space-rail-my-brain'),
            tooltip: 'My Brain · DMs & @Ino',
            selected: isHome,
            unreadCount: myBrainUnreadCount,
            mentionCount: 0,
            hasActiveVoice: false,
            onTap: controller.selectMyBrain,
            child: Icon(
              LucideIcons.sparkles,
              size: 18,
              color: isHome ? c.onAccent : c.textStrong,
            ),
          ),
          Padding(
            padding: EdgeInsets.symmetric(
              horizontal: tokens.p14,
              vertical: tokens.p8,
            ),
            child: Container(height: 1, color: c.borderHairline),
          ),
          Expanded(
            child: ListView.separated(
              padding: EdgeInsets.symmetric(vertical: tokens.p4),
              itemCount: controller.spaces.length,
              separatorBuilder: (_, _) => SizedBox(height: tokens.p8),
              itemBuilder: (context, index) {
                final space = controller.spaces[index];
                final selected = controller.activeSpaceId == space.spaceId;
                final hasVoice =
                    space.hasActiveVoice ||
                    controller.voiceLounge?.spaceId == space.spaceId;
                return _RailPill(
                  key: ValueKey('space-rail-item:${space.spaceId}'),
                  tooltip: space.title,
                  selected: selected,
                  unreadCount: space.unreadCount,
                  mentionCount: space.mentionCount,
                  hasActiveVoice: hasVoice,
                  onTap: () => controller.selectSpace(space.spaceId),
                  child: Text(
                    _initialsOf(space.title),
                    style: UiType.textStyle(
                      13,
                      weight: FontWeight.w700,
                      color: selected ? c.onAccent : c.textStrong,
                    ),
                  ),
                );
              },
            ),
          ),
          Padding(
            padding: EdgeInsets.only(bottom: tokens.p12, top: tokens.p6),
            child: Tooltip(
              message: 'Create or Join Space',
              child: InkWell(
                key: const ValueKey('space-rail-add-btn'),
                onTap: onCreateOrJoinSpace,
                borderRadius: BorderRadius.circular(tokens.card),
                child: Container(
                  width: 40,
                  height: 40,
                  decoration: BoxDecoration(
                    color: c.surfaceCard,
                    borderRadius: BorderRadius.circular(tokens.card),
                    border: Border.all(color: c.borderHairline),
                  ),
                  child: Icon(LucideIcons.plus, size: 18, color: c.accent),
                ),
              ),
            ),
          ),
        ],
      ),
    );
  }

  static String _initialsOf(String title) {
    final words = title
        .trim()
        .split(RegExp(r'\s+'))
        .where((w) => w.isNotEmpty)
        .toList();
    if (words.isEmpty) return 'SP';
    if (words.length == 1) {
      final w = words.first;
      return (w.length >= 2 ? w.substring(0, 2) : w).toUpperCase();
    }
    return '${words[0][0]}${words[1][0]}'.toUpperCase();
  }
}

class _RailPill extends StatelessWidget {
  const _RailPill({
    super.key,
    required this.tooltip,
    required this.selected,
    required this.unreadCount,
    required this.mentionCount,
    required this.hasActiveVoice,
    required this.onTap,
    required this.child,
  });

  final String tooltip;
  final bool selected;
  final int unreadCount;
  final int mentionCount;
  final bool hasActiveVoice;
  final VoidCallback onTap;
  final Widget child;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final badgeCount = mentionCount > 0 ? mentionCount : unreadCount;
    final isMention = mentionCount > 0;

    return SizedBox(
      height: 44,
      width: SpaceRail.width,
      child: Stack(
        alignment: Alignment.center,
        children: [
          if (selected || unreadCount > 0)
            Positioned(
              left: 0,
              child: AnimatedContainer(
                duration: tokens.fast,
                curve: tokens.ease,
                width: 3.5,
                height: selected ? 26 : 10,
                decoration: BoxDecoration(
                  color: selected ? c.accent : c.textMuted,
                  borderRadius: BorderRadius.horizontal(
                    right: Radius.circular(tokens.bar),
                  ),
                ),
              ),
            ),
          Tooltip(
            message: tooltip,
            child: InkWell(
              onTap: onTap,
              borderRadius: BorderRadius.circular(
                selected ? tokens.card : tokens.panel,
              ),
              child: AnimatedContainer(
                duration: tokens.fast,
                curve: tokens.ease,
                width: 40,
                height: 40,
                alignment: Alignment.center,
                decoration: BoxDecoration(
                  color: selected ? c.accent : c.surfaceCard,
                  borderRadius: BorderRadius.circular(
                    selected ? tokens.card : tokens.panel,
                  ),
                  border: Border.all(
                    color: selected ? c.accent : c.borderHairline,
                  ),
                ),
                child: child,
              ),
            ),
          ),
          if (hasActiveVoice)
            Positioned(
              right: 8,
              top: 2,
              child: Container(
                key: const ValueKey('space-rail-voice-indicator'),
                width: 14,
                height: 14,
                decoration: BoxDecoration(
                  color: c.doneBg,
                  shape: BoxShape.circle,
                  border: Border.all(color: c.done, width: 1.5),
                ),
                child: Icon(LucideIcons.volume2, size: 8, color: c.done),
              ),
            ),
          if (badgeCount > 0)
            Positioned(
              right: 6,
              bottom: 0,
              child: Container(
                padding: EdgeInsets.symmetric(
                  horizontal: tokens.p4,
                  vertical: 1,
                ),
                decoration: BoxDecoration(
                  color: isMention ? c.error : c.accent,
                  borderRadius: BorderRadius.circular(tokens.pill),
                ),
                child: Text(
                  badgeCount > 99 ? '99+' : '$badgeCount',
                  style: UiType.tabularStyle(
                    11.5,
                    weight: FontWeight.w700,
                    color: c.onAccent,
                  ),
                ),
              ),
            ),
        ],
      ),
    );
  }
}
