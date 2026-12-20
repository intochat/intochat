part of 'friends_panel_view.dart';

class _ConnectedFriendRow extends StatelessWidget {
  const _ConnectedFriendRow({
    required this.friend,
    required this.compact,
    required this.busy,
    this.onMessage,
    this.onAudioCall,
    this.onVideoCall,
    required this.onUnfriend,
  });

  final FriendEntryDto friend;
  final bool compact;
  final bool busy;
  final VoidCallback? onMessage;
  final VoidCallback? onAudioCall;
  final VoidCallback? onVideoCall;
  final VoidCallback onUnfriend;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      key: ValueKey('friend-row:${friend.account}'),
      constraints: const BoxConstraints(minHeight: 58),
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
      child: Row(
        children: [
          UiAvatar(
            name: friend.displayName,
            imageUrl: friend.avatarUrl,
            size: 36,
            statusIcon: LucideIcons.lock,
            statusColor: c.done,
            statusLabel: 'Encrypted DM',
          ),
          const SizedBox(width: 12),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              mainAxisSize: MainAxisSize.min,
              children: [
                Row(
                  children: [
                    Flexible(
                      child: Text(
                        friend.displayName,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.textStyle(
                          14,
                          weight: FontWeight.w600,
                          color: c.textStrong,
                        ),
                      ),
                    ),
                    if (friend.atHandle.isNotEmpty) ...[
                      const SizedBox(width: 6),
                      Flexible(
                        child: Text(
                          friend.atHandle,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: UiType.textStyle(12.5, color: c.textMuted),
                        ),
                      ),
                    ],
                  ],
                ),
                const SizedBox(height: 2),
                Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Icon(LucideIcons.lock, size: 12, color: c.done),
                    const SizedBox(width: 5),
                    Flexible(
                      child: Text(
                        friend.statusLine ?? 'Encrypted DM',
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
          const SizedBox(width: 8),
          if (compact) ...[
            UiMixIconButton(
              key: ValueKey('friend-message:${friend.account}'),
              icon: LucideIcons.messageSquare,
              tooltip: 'Message ${friend.displayName}',
              onPressed: onMessage,
            ),
            if (onAudioCall != null)
              UiMixIconButton(
                key: ValueKey('friend-call:${friend.account}'),
                icon: LucideIcons.phone,
                tooltip: 'Voice call ${friend.displayName}',
                onPressed: onAudioCall,
              ),
            if (onVideoCall != null)
              UiMixIconButton(
                key: ValueKey('friend-video:${friend.account}'),
                icon: LucideIcons.video,
                tooltip: 'Video call ${friend.displayName}',
                onPressed: onVideoCall,
              ),
          ] else ...[
            UiMixButton.preset(
              key: ValueKey('friend-message:${friend.account}'),
              label: 'Message',
              iconData: LucideIcons.messageSquare,
              style: UiMixButtonStyle.secondary,
              compact: true,
              onPressed: onMessage,
            ),
            if (onAudioCall != null) ...[
              const SizedBox(width: 6),
              UiMixIconButton(
                key: ValueKey('friend-call:${friend.account}'),
                icon: LucideIcons.phone,
                tooltip: 'Voice call ${friend.displayName}',
                onPressed: onAudioCall,
              ),
            ],
            if (onVideoCall != null) ...[
              const SizedBox(width: 2),
              UiMixIconButton(
                key: ValueKey('friend-video:${friend.account}'),
                icon: LucideIcons.video,
                tooltip: 'Video call ${friend.displayName}',
                onPressed: onVideoCall,
              ),
            ],
          ],
          const SizedBox(width: 2),
          _FriendMoreMenuButton(
            buttonKey: ValueKey('friend-more:${friend.account}'),
            enabled: !busy,
            onUnfriend: onUnfriend,
          ),
        ],
      ),
    );
  }
}

class _FriendMoreMenuButton extends StatefulWidget {
  const _FriendMoreMenuButton({
    required this.buttonKey,
    required this.enabled,
    required this.onUnfriend,
  });

  final Key buttonKey;
  final bool enabled;
  final VoidCallback onUnfriend;

  @override
  State<_FriendMoreMenuButton> createState() => _FriendMoreMenuButtonState();
}

class _FriendMoreMenuButtonState extends State<_FriendMoreMenuButton> {
  final _portalController = OverlayPortalController();
  final _link = LayerLink();

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return CompositedTransformTarget(
      link: _link,
      child: OverlayPortal(
        controller: _portalController,
        overlayChildBuilder: (context) => Stack(
          children: [
            Positioned.fill(
              child: GestureDetector(
                behavior: HitTestBehavior.translucent,
                onTap: _portalController.hide,
              ),
            ),
            CompositedTransformFollower(
              link: _link,
              targetAnchor: Alignment.bottomRight,
              followerAnchor: Alignment.topRight,
              offset: const Offset(0, 4),
              showWhenUnlinked: false,
              child: Container(
                decoration: BoxDecoration(
                  color: c.surfaceCard,
                  borderRadius: BorderRadius.circular(UiRadius.button),
                  border: Border.all(color: c.borderHairline),
                  boxShadow: UiShadows.md(c),
                ),
                child: NakedButton(
                  onPressed: () {
                    _portalController.hide();
                    widget.onUnfriend();
                  },
                  child: Padding(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 12,
                      vertical: 10,
                    ),
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Icon(LucideIcons.userMinus, size: 15, color: c.error),
                        const SizedBox(width: 8),
                        Text(
                          'Remove friend…',
                          style: UiType.textStyle(
                            13,
                            weight: FontWeight.w500,
                            color: c.error,
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ],
        ),
        child: UiMixIconButton(
          key: widget.buttonKey,
          icon: LucideIcons.ellipsis,
          tooltip: 'More actions',
          onPressed: widget.enabled ? _portalController.toggle : null,
        ),
      ),
    );
  }
}
