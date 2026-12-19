part of 'personal_profile_sheet.dart';

extension _PersonalProfileSheetFriendsTab on _PersonalProfileSheetState {
  Widget _buildFriendsTab(BuildContext context, UiColors c, UiTokens t) {
    final friends = _friendsDir.friends;
    final incoming = _friendsDir.incomingRequests;

    return SingleChildScrollView(
      padding: const EdgeInsets.all(20),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Expanded(
                child: Text(
                  'Connected Friends (${friends.length})',
                  style: UiType.textStyle(
                    14,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
              ),
              if (widget.onOpenFriendsWorkspace != null)
                UiMixButton.preset(
                  key: const ValueKey('personal-profile-open-friends-btn'),
                  label: 'Add or Manage Friends →',
                  iconData: LucideIcons.userPlus,
                  style: UiMixButtonStyle.primary,
                  compact: true,
                  allowEllipsis: false,
                  onPressed: () {
                    Navigator.of(context).pop();
                    widget.onOpenFriendsWorkspace!();
                  },
                ),
            ],
          ),
          if (incoming.isNotEmpty) ...[
            const SizedBox(height: 10),
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 9),
              decoration: BoxDecoration(
                color: c.accentTint,
                borderRadius: BorderRadius.circular(t.sm),
                border: Border.all(color: c.accent.withValues(alpha: 0.35)),
              ),
              child: Text(
                'You have ${incoming.length} pending incoming friend request(s). Open People & Friends to accept.',
                style: UiType.textStyle(12.5, color: c.textStrong),
              ),
            ),
          ],
          const SizedBox(height: 14),
          if (friends.isEmpty)
            Container(
              padding: const EdgeInsets.all(24),
              decoration: BoxDecoration(
                color: c.surfaceSunk,
                borderRadius: BorderRadius.circular(t.card),
                border: Border.all(color: c.borderHairline),
              ),
              child: Column(
                children: [
                  Icon(LucideIcons.users, size: 28, color: c.textMuted),
                  const SizedBox(height: 8),
                  Text(
                    'No connected friends yet',
                    style: UiType.textStyle(
                      13.5,
                      weight: FontWeight.w600,
                      color: c.textStrong,
                    ),
                  ),
                  const SizedBox(height: 4),
                  Text(
                    'Claim your @${_profile.handle} handle and share a 15-minute friend code or search by @handle in People & Friends.',
                    textAlign: TextAlign.center,
                    style: UiType.textStyle(12.5, color: c.textMuted),
                  ),
                ],
              ),
            )
          else
            for (final f in friends)
              Container(
                margin: const EdgeInsets.only(bottom: 8),
                padding: const EdgeInsets.symmetric(
                  horizontal: 12,
                  vertical: 10,
                ),
                decoration: BoxDecoration(
                  color: c.surfaceSunk,
                  borderRadius: BorderRadius.circular(t.card),
                  border: Border.all(color: c.borderHairline),
                ),
                child: Row(
                  children: [
                    UiAvatar(
                      name: f.displayName.isNotEmpty ? f.displayName : f.handle,
                      size: 36,
                    ),
                    const SizedBox(width: 10),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            f.displayName.isNotEmpty
                                ? f.displayName
                                : '@${f.handle}',
                            style: UiType.textStyle(
                              13.5,
                              weight: FontWeight.w600,
                              color: c.textStrong,
                            ),
                          ),
                          Text(
                            '@${f.handle}  ·  Brain: ${f.brainId}',
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: UiType.textStyle(12, color: c.textMuted),
                          ),
                        ],
                      ),
                    ),
                  ],
                ),
              ),
        ],
      ),
    );
  }
}
