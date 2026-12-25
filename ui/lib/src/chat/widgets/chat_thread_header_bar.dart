import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import 'package:intochat_os_flutter_shell/src/chat/patterns/patterns.dart';

import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import 'chat_trust_posture_badge.dart';

export 'chat_incoming_call_banner.dart';
export 'chat_trust_posture_badge.dart';

class ChatThreadHeaderBar extends StatelessWidget {
  const ChatThreadHeaderBar({
    super.key,
    required this.title,
    required this.isInoThread,
    required this.statusIcon,
    required this.statusColor,
    required this.statusLabel,
    required this.showSidebarToggle,
    required this.onToggleSidebar,
    this.avatarUrl,
    this.online = false,
    this.needsResponse = false,
    this.canCall = false,
    this.callStarting = false,
    this.onVoiceCall,
    this.onVideoCall,
    this.hasThread = false,
    this.pinned = false,
    this.onTogglePin,
    this.canManageMembers = false,
    this.canRename = false,
    this.canArchive = false,
    this.canLeave = false,
    this.onMenuAction,
    this.trustPosture,
    this.showInoRoomOnlyChip = false,
  });

  final String title;
  final bool isInoThread;
  final String? avatarUrl;
  final bool online;
  final IconData statusIcon;
  final Color statusColor;
  final String statusLabel;
  final bool showSidebarToggle;
  final VoidCallback onToggleSidebar;
  final bool needsResponse;
  final bool canCall;
  final bool callStarting;
  final VoidCallback? onVoiceCall;
  final VoidCallback? onVideoCall;
  final bool hasThread;
  final bool pinned;
  final VoidCallback? onTogglePin;
  final bool canManageMembers;
  final bool canRename;
  final bool canArchive;
  final bool canLeave;
  final ValueChanged<String>? onMenuAction;
  final String? trustPosture;
  final bool showInoRoomOnlyChip;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return LayoutBuilder(
      builder: (context, constraints) {
        final maxW = constraints.hasBoundedWidth ? constraints.maxWidth : 800.0;
        final isCompact = maxW < 460;
        final isUltraCompact = maxW < 360;
        final btnSize = isUltraCompact ? 26.0 : 30.0;
        final btnIconSize = isUltraCompact ? 14.0 : 15.0;
        final gap = isUltraCompact ? 2.0 : 4.0;
        final foldPin = isUltraCompact && hasThread;
        final showMoreMenu =
            hasThread && (canRename || canArchive || canLeave || foldPin);

        return Container(
          key: const ValueKey('chat-thread-header'),
          height: 52,
          padding: EdgeInsets.symmetric(horizontal: isUltraCompact ? 10 : 14),
          decoration: BoxDecoration(
            color: c.surfacePage,
            border: Border(bottom: BorderSide(color: c.borderHairline)),
          ),
          child: Row(
            children: [
              if (showSidebarToggle) ...[
                UiMixIconButton(
                  key: const ValueKey('chat-header-show-sidebar'),
                  icon: LucideIcons.panelLeftOpen,
                  tooltip: 'Show sidebar',
                  size: btnSize,
                  iconSize: isUltraCompact ? 14 : 16,
                  onPressed: onToggleSidebar,
                ),
                SizedBox(width: isUltraCompact ? 4 : 8),
              ],
              if (isInoThread)
                UiInoTile(size: isUltraCompact ? 26 : 30)
              else
                UiAvatar(
                  name: title,
                  imageUrl: avatarUrl,
                  size: isUltraCompact ? 26 : 30,
                  statusIcon: online ? LucideIcons.lock : null,
                  statusColor: c.done,
                ),
              SizedBox(width: isUltraCompact ? 8 : 10),
              Expanded(
                child: Column(
                  mainAxisAlignment: MainAxisAlignment.center,
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      title,
                      key: const ValueKey('chat-header-title'),
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(
                        15,
                        weight: FontWeight.w600,
                        color: c.textStrong,
                      ),
                    ),
                    Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Icon(statusIcon, size: 11.5, color: statusColor),
                        const SizedBox(width: 4),
                        Flexible(
                          child: Text(
                            statusLabel,
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: UiType.textStyle(12, color: c.textMuted),
                          ),
                        ),
                      ],
                    ),
                  ],
                ),
              ),
              if (!isCompact) ...[
                const SizedBox(width: 8),
                ChatTrustPostureBadge(
                  trustPosture: trustPosture,
                  isInoThread: isInoThread,
                  showInoRoomOnlyChip: showInoRoomOnlyChip,
                ),
              ],
              if (needsResponse) ...[
                SizedBox(width: isUltraCompact ? 4 : 8),
                Tooltip(
                  message: 'Needs your response',
                  child: Container(
                    key: const ValueKey('chat-header-needs-response'),
                    padding: EdgeInsets.symmetric(
                      horizontal: isUltraCompact ? 6 : 8,
                      vertical: 3,
                    ),
                    decoration: BoxDecoration(
                      color: c.accentTint,
                      borderRadius: BorderRadius.circular(UiRadius.pill),
                      border: Border.all(
                        color: c.accent.withValues(alpha: 0.35),
                      ),
                    ),
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Icon(LucideIcons.hand, size: 12, color: c.accent),
                        if (!isUltraCompact) ...[
                          const SizedBox(width: 5),
                          Text(
                            isCompact ? 'Respond' : 'Needs your response',
                            style: UiType.textStyle(
                              12,
                              weight: FontWeight.w600,
                              color: c.accent,
                            ),
                          ),
                        ],
                      ],
                    ),
                  ),
                ),
              ],
              if (canCall && hasThread) ...[
                SizedBox(width: gap),
                UiMixIconButton(
                  key: const ValueKey('chat-header-voice-call-btn'),
                  icon: LucideIcons.phone,
                  tooltip: 'Voice call',
                  size: btnSize,
                  iconSize: btnIconSize,
                  onPressed: callStarting ? null : onVoiceCall,
                ),
                SizedBox(width: gap),
                UiMixIconButton(
                  key: const ValueKey('chat-header-video-call-btn'),
                  icon: LucideIcons.video,
                  tooltip: 'Video call',
                  size: btnSize,
                  iconSize: btnIconSize,
                  onPressed: callStarting ? null : onVideoCall,
                ),
              ],
              if (hasThread && !foldPin) ...[
                SizedBox(width: gap),
                UiMixIconButton(
                  key: const ValueKey('chat-header-pin-btn'),
                  icon: pinned ? LucideIcons.pinOff : LucideIcons.pin,
                  tooltip: pinned ? 'Unpin' : 'Pin',
                  size: btnSize,
                  iconSize: btnIconSize,
                  onPressed: onTogglePin,
                ),
              ],
              if (showMoreMenu) ...[
                SizedBox(width: gap),
                PopupMenuButton<String>(
                  key: const ValueKey('chat-header-more-btn'),
                  tooltip: 'More options',
                  padding: EdgeInsets.zero,
                  color: c.surfaceCard,
                  surfaceTintColor: UiColors.transparent,
                  shape: RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(UiRadius.input),
                    side: BorderSide(color: c.borderHairline),
                  ),
                  onSelected: onMenuAction,
                  itemBuilder: (_) => [
                    if (foldPin)
                      PopupMenuItem(
                        value: 'pin',
                        child: _HeaderMenuRow(
                          icon: pinned ? LucideIcons.pinOff : LucideIcons.pin,
                          label: pinned ? 'Unpin' : 'Pin',
                        ),
                      ),
                    if (canManageMembers)
                      const PopupMenuItem(
                        value: 'members',
                        child: _HeaderMenuRow(
                          icon: LucideIcons.users,
                          label: 'Members',
                        ),
                      ),
                    if (canRename)
                      const PopupMenuItem(
                        value: 'rename',
                        child: _HeaderMenuRow(
                          icon: LucideIcons.pencil,
                          label: 'Rename chat',
                        ),
                      ),
                    if (canArchive)
                      const PopupMenuItem(
                        value: 'archive',
                        child: _HeaderMenuRow(
                          icon: LucideIcons.archive,
                          label: 'Move to History',
                        ),
                      ),
                    if (canLeave)
                      const PopupMenuItem(
                        value: 'leave',
                        child: _HeaderMenuRow(
                          icon: LucideIcons.logOut,
                          label: 'Leave room',
                          danger: true,
                        ),
                      ),
                  ],
                  child: SizedBox(
                    width: btnSize,
                    height: btnSize,
                    child: Center(
                      child: Icon(
                        LucideIcons.ellipsis,
                        size: isUltraCompact ? 14 : 16,
                        color: c.textMuted,
                      ),
                    ),
                  ),
                ),
              ],
            ],
          ),
        );
      },
    );
  }
}

class _HeaderMenuRow extends StatelessWidget {
  const _HeaderMenuRow({
    required this.icon,
    required this.label,
    this.danger = false,
  });

  final IconData icon;
  final String label;
  final bool danger;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        Icon(icon, size: 14, color: danger ? c.error : c.textMuted),
        const SizedBox(width: 10),
        Text(
          label,
          style: UiType.textStyle(13, color: danger ? c.error : c.textStrong),
        ),
      ],
    );
  }
}
