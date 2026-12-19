part of 'personal_profile_sheet.dart';

extension _PersonalProfileSheetHeader on _PersonalProfileSheetState {
  Widget _buildHeroHeader(
    BuildContext context,
    UiColors c, {
    required String liveName,
    required String liveAvatar,
    required String liveHandle,
    required String? email,
    required String brainId,
    required bool isGuest,
  }) {
    return Container(
      padding: const EdgeInsets.fromLTRB(20, 18, 16, 16),
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        border: Border(bottom: BorderSide(color: c.borderHairline)),
      ),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.center,
        children: [
          Stack(
            clipBehavior: Clip.none,
            children: [
              UiAvatar(
                key: const ValueKey('personal-profile-hero-avatar'),
                name: liveName,
                imageUrl: liveAvatar.isEmpty ? null : liveAvatar,
                size: 56,
              ),
              Positioned(
                right: -2,
                bottom: -2,
                child: Tooltip(
                  message: 'Upload profile photo',
                  child: InkWell(
                    key: const ValueKey('personal-profile-upload-photo'),
                    onTap: _pickAvatarPhoto,
                    borderRadius: BorderRadius.circular(99),
                    child: Container(
                      width: 24,
                      height: 24,
                      decoration: BoxDecoration(
                        color: c.accent,
                        shape: BoxShape.circle,
                        border: Border.all(color: c.surfaceCard, width: 2),
                      ),
                      child: Icon(
                        LucideIcons.camera,
                        size: 12,
                        color: c.onAccent,
                      ),
                    ),
                  ),
                ),
              ),
            ],
          ),
          const SizedBox(width: 14),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              mainAxisSize: MainAxisSize.min,
              children: [
                Row(
                  children: [
                    Flexible(
                      child: Text(
                        liveName,
                        key: const ValueKey('personal-profile-hero-name'),
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.displayStyle(
                          20,
                          weight: FontWeight.w700,
                          color: c.textStrong,
                        ),
                      ),
                    ),
                    const SizedBox(width: 8),
                    Container(
                      padding: const EdgeInsets.symmetric(
                        horizontal: 8,
                        vertical: 3,
                      ),
                      decoration: BoxDecoration(
                        color: c.surfaceCard,
                        borderRadius: BorderRadius.circular(99),
                        border: Border.all(color: c.borderHairline),
                      ),
                      child: Row(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          Icon(
                            isGuest
                                ? LucideIcons.clock
                                : LucideIcons.shieldCheck,
                            size: 12,
                            color: isGuest ? c.working : c.done,
                          ),
                          const SizedBox(width: 5),
                          Text(
                            isGuest ? 'Guest · Temp RAM' : 'Verified Brain',
                            style: UiType.textStyle(
                              11.5,
                              weight: FontWeight.w600,
                              color: c.textBody,
                            ),
                          ),
                        ],
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 3),
                Text(
                  [
                    '@$liveHandle',
                    if (email != null && email.isNotEmpty) email,
                    'Brain: $brainId',
                  ].join('  ·  '),
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(12.5, color: c.textMuted),
                ),
              ],
            ),
          ),
          IconButton(
            key: const ValueKey('personal-profile-close-btn'),
            tooltip: 'Close',
            onPressed: () => Navigator.of(context).pop(),
            icon: Icon(LucideIcons.x, size: 18, color: c.textMuted),
          ),
        ],
      ),
    );
  }

  Widget _buildTabBar(BuildContext context, UiColors c) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 8),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        border: Border(bottom: BorderSide(color: c.borderHairline)),
      ),
      child: Row(
        children: [
          Expanded(
            child: SingleChildScrollView(
              scrollDirection: Axis.horizontal,
              child: Row(
                children: [
                  _TabPill(
                    tabKey: const ValueKey('personal-profile-tab-overview'),
                    icon: LucideIcons.userCheck,
                    label: 'Profile & Identity',
                    selected: _tab == PersonalProfileTab.overview,
                    onTap: () => _updateState(
                      () => _tab = PersonalProfileTab.overview,
                    ),
                  ),
                  const SizedBox(width: 6),
                  _TabPill(
                    tabKey: const ValueKey('personal-profile-tab-friends'),
                    icon: LucideIcons.users,
                    label: 'Friends (${_friendsDir.friends.length})',
                    selected: _tab == PersonalProfileTab.friends,
                    onTap: () => _updateState(
                      () => _tab = PersonalProfileTab.friends,
                    ),
                  ),
                  const SizedBox(width: 6),
                  _TabPill(
                    tabKey: const ValueKey('personal-profile-tab-posts'),
                    icon: LucideIcons.newspaper,
                    label:
                        'Posts (${_ownPosts.length + _friendPosts.length})',
                    selected: _tab == PersonalProfileTab.posts,
                    onTap: () => _updateState(
                      () => _tab = PersonalProfileTab.posts,
                    ),
                  ),
                ],
              ),
            ),
          ),
          if (widget.onOpenFullSettings != null) ...[
            const SizedBox(width: 8),
            UiMixButton.preset(
              key: const ValueKey('personal-profile-open-settings-btn'),
              label: 'Settings',
              iconData: LucideIcons.settings,
              style: UiMixButtonStyle.link,
              compact: true,
              allowEllipsis: false,
              onPressed: () {
                Navigator.of(context).pop();
                widget.onOpenFullSettings!();
              },
            ),
          ],
        ],
      ),
    );
  }

  Widget _buildStatusBanner(UiColors c) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 8),
      color: _statusIsError ? c.errorBg : c.accentTint,
      child: Row(
        children: [
          Icon(
            _statusIsError ? LucideIcons.circleAlert : LucideIcons.check,
            size: 14,
            color: _statusIsError ? c.error : c.accent,
          ),
          const SizedBox(width: 8),
          Expanded(
            child: Text(
              _statusBanner!,
              style: UiType.textStyle(
                12.5,
                color: _statusIsError ? c.error : c.textStrong,
              ),
            ),
          ),
          InkWell(
            onTap: () => _updateState(() => _statusBanner = null),
            child: Icon(LucideIcons.x, size: 13, color: c.textMuted),
          ),
        ],
      ),
    );
  }
}
