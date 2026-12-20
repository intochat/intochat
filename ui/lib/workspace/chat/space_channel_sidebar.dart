import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'spaces_client.dart';
import 'spaces_controller.dart';
import 'voice_dock_bar.dart';

class SpaceChannelSidebar extends StatelessWidget {
  const SpaceChannelSidebar({
    super.key,
    required this.controller,
    required this.onAddChannel,
    this.onCopyInvite,
    this.onToggleRightDrawer,
  });

  static const double width = 240;

  final SpacesController controller;
  final ValueChanged<String?> onAddChannel;
  final VoidCallback? onCopyInvite;
  final VoidCallback? onToggleRightDrawer;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final space = controller.activeSpace;

    return Container(
      key: const ValueKey('space-channel-sidebar'),
      width: width,
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        border: Border(right: BorderSide(color: c.borderHairline)),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          _buildHeader(context, c, tokens, space),
          Expanded(
            child: space == null
                ? Center(
                    child: Text(
                      'Loading Space…',
                      style: UiType.textStyle(12.5, color: c.textMuted),
                    ),
                  )
                : ListView(
                    padding: EdgeInsets.symmetric(
                      horizontal: tokens.p8,
                      vertical: tokens.p8,
                    ),
                    children: [
                      for (final cat in space.categories) ...[
                        _CategoryHeader(
                          category: cat,
                          collapsed: controller.isCategoryCollapsed(
                            cat.categoryId,
                          ),
                          onToggle: () =>
                              controller.toggleCategory(cat.categoryId),
                          onAdd: () => onAddChannel(cat.categoryId),
                        ),
                        if (!controller.isCategoryCollapsed(cat.categoryId))
                          for (final ch in space.channels.where(
                            (ch) => ch.categoryId == cat.categoryId,
                          ))
                            _ChannelTile(
                              channel: ch,
                              selected:
                                  controller.activeChannelId == ch.channelId ||
                                  controller.voiceLounge?.channelId ==
                                      ch.channelId,
                              voiceConnected:
                                  controller.voiceLounge?.channelId ==
                                  ch.channelId,
                              onTap: () =>
                                  controller.selectChannel(ch.channelId),
                            ),
                        SizedBox(height: tokens.p8),
                      ],
                    ],
                  ),
          ),
          if (controller.voiceLounge != null)
            VoiceDockBar(controller: controller),
        ],
      ),
    );
  }

  Widget _buildHeader(
    BuildContext context,
    UiColors c,
    UiTokens tokens,
    SpaceSnapshotDto? space,
  ) {
    return Container(
      height: 52,
      padding: EdgeInsets.symmetric(horizontal: tokens.p12),
      decoration: BoxDecoration(
        border: Border(bottom: BorderSide(color: c.borderHairline)),
      ),
      child: Row(
        children: [
          Expanded(
            child: Text(
              space?.title ?? 'Space',
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(
                15,
                weight: FontWeight.w700,
                color: c.textStrong,
              ),
            ),
          ),
          if (onCopyInvite != null)
            UiMixIconButton(
              key: const ValueKey('space-copy-invite-btn'),
              icon: LucideIcons.userPlus,
              tooltip: 'Copy Space invite link',
              size: 28,
              iconSize: 14,
              onPressed: onCopyInvite,
            ),
          if (onToggleRightDrawer != null) ...[
            SizedBox(width: tokens.p4),
            UiMixIconButton(
              key: const ValueKey('space-toggle-members-btn'),
              icon: LucideIcons.users,
              tooltip: 'Members & Sub-Threads',
              size: 28,
              iconSize: 14,
              onPressed: onToggleRightDrawer,
            ),
          ],
        ],
      ),
    );
  }
}

class _CategoryHeader extends StatelessWidget {
  const _CategoryHeader({
    required this.category,
    required this.collapsed,
    required this.onToggle,
    required this.onAdd,
  });

  final SpaceCategoryDto category;
  final bool collapsed;
  final VoidCallback onToggle;
  final VoidCallback onAdd;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Padding(
      padding: EdgeInsets.only(top: tokens.p4, bottom: tokens.p2),
      child: Row(
        children: [
          Expanded(
            child: MouseRegion(
              cursor: SystemMouseCursors.click,
              child: GestureDetector(
                key: ValueKey('space-category:${category.categoryId}'),
                onTap: onToggle,
                child: Padding(
                  padding: EdgeInsets.symmetric(
                    horizontal: tokens.p4,
                    vertical: tokens.p4,
                  ),
                  child: Row(
                    children: [
                      Icon(
                        collapsed
                            ? LucideIcons.chevronRight
                            : LucideIcons.chevronDown,
                        size: 13,
                        color: c.textMuted,
                      ),
                      SizedBox(width: tokens.p4),
                      Expanded(
                        child: Text(
                          category.title.toUpperCase(),
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: UiType.textStyle(
                            11.5,
                            weight: FontWeight.w700,
                            color: c.textMuted,
                          ),
                        ),
                      ),
                    ],
                  ),
                ),
              ),
            ),
          ),
          UiMixIconButton(
            key: ValueKey('space-add-channel:${category.categoryId}'),
            icon: LucideIcons.plus,
            tooltip: 'Create channel in ${category.title}',
            size: 22,
            iconSize: 13,
            onPressed: onAdd,
          ),
        ],
      ),
    );
  }
}

class _ChannelTile extends StatelessWidget {
  const _ChannelTile({
    required this.channel,
    required this.selected,
    required this.voiceConnected,
    required this.onTap,
  });

  final SpaceChannelDto channel;
  final bool selected;
  final bool voiceConnected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final icon = _iconForKind(channel.kind);

    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 1.5),
      child: MouseRegion(
        cursor: SystemMouseCursors.click,
        child: GestureDetector(
          key: ValueKey('space-channel:${channel.channelId}'),
          onTap: onTap,
          child: Container(
            height: 32,
            padding: EdgeInsets.symmetric(horizontal: tokens.p8),
            decoration: BoxDecoration(
              color: selected ? c.selectedOverlay : UiColors.transparent,
              borderRadius: BorderRadius.circular(tokens.sm),
            ),
            child: Row(
              children: [
                Icon(
                  icon,
                  size: 15,
                  color: voiceConnected
                      ? c.done
                      : (selected ? c.textStrong : c.textMuted),
                ),
                SizedBox(width: tokens.p8),
                Expanded(
                  child: Text(
                    channel.name,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      13.5,
                      weight: selected || channel.unreadCount > 0
                          ? FontWeight.w600
                          : FontWeight.w500,
                      color: selected ? c.textStrong : c.textBody,
                    ),
                  ),
                ),
                if (voiceConnected || channel.activeVoiceCount > 0)
                  Container(
                    padding: EdgeInsets.symmetric(
                      horizontal: tokens.p6,
                      vertical: 1,
                    ),
                    decoration: BoxDecoration(
                      color: c.doneBg,
                      borderRadius: BorderRadius.circular(tokens.pill),
                    ),
                    child: Text(
                      voiceConnected ? 'LIVE' : '${channel.activeVoiceCount}',
                      style: UiType.tabularStyle(
                        11.5,
                        weight: FontWeight.w700,
                        color: c.done,
                      ),
                    ),
                  )
                else if (channel.unreadCount > 0)
                  Container(
                    padding: EdgeInsets.symmetric(
                      horizontal: tokens.p6,
                      vertical: 1,
                    ),
                    decoration: BoxDecoration(
                      color: c.accentTint,
                      borderRadius: BorderRadius.circular(tokens.pill),
                    ),
                    child: Text(
                      '${channel.unreadCount}',
                      style: UiType.tabularStyle(
                        11.5,
                        weight: FontWeight.w700,
                        color: c.accent,
                      ),
                    ),
                  ),
              ],
            ),
          ),
        ),
      ),
    );
  }

  static IconData _iconForKind(SpaceChannelKind kind) => switch (kind) {
    SpaceChannelKind.text => LucideIcons.hash,
    SpaceChannelKind.feed => LucideIcons.megaphone,
    SpaceChannelKind.voiceStage => LucideIcons.volume2,
    SpaceChannelKind.agentOps => LucideIcons.zap,
    SpaceChannelKind.mediaVault => LucideIcons.image,
  };
}
