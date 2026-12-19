part of 'personal_profile_sheet.dart';

extension _PersonalProfileSheetOverviewTab on _PersonalProfileSheetState {
  Widget _buildOverviewTab(
    BuildContext context,
    UiColors c,
    UiTokens t, {
    required String accountId,
    required String brainId,
    required String? email,
    required String? idp,
    required String? authMethod,
    required bool isGuest,
  }) {
    final authSummary = isGuest
        ? 'Ephemeral Guest Session (24h Temp RAM)'
        : [
            if (idp != null && idp.isNotEmpty) idp,
            if (authMethod != null && authMethod.isNotEmpty) authMethod,
            if ((idp == null || idp.isEmpty) &&
                (authMethod == null || authMethod.isEmpty))
              'Local / Session Authenticated',
          ].join(' · ');

    return SingleChildScrollView(
      padding: const EdgeInsets.all(20),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          if (isGuest && widget.onSaveGuestBrain != null) ...[
            Container(
              padding: const EdgeInsets.all(14),
              decoration: BoxDecoration(
                color: c.accentTint,
                borderRadius: BorderRadius.circular(t.card),
                border: Border.all(color: c.accent.withValues(alpha: 0.45)),
              ),
              child: Wrap(
                alignment: WrapAlignment.spaceBetween,
                crossAxisAlignment: WrapCrossAlignment.center,
                spacing: 12,
                runSpacing: 10,
                children: [
                  ConstrainedBox(
                    constraints: const BoxConstraints(maxWidth: 380),
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Icon(LucideIcons.sparkles, size: 16, color: c.accent),
                        const SizedBox(width: 10),
                        Expanded(
                          child: Text(
                            'You are using a temporary guest brain. Sign in to claim this brain permanently and keep your keys, chats, and profile.',
                            style: UiType.textStyle(12.5, color: c.textStrong),
                          ),
                        ),
                      ],
                    ),
                  ),
                  UiMixButton.preset(
                    label: 'Save My Brain →',
                    style: UiMixButtonStyle.primary,
                    compact: true,
                    allowEllipsis: false,
                    onPressed: () {
                      Navigator.of(context).pop();
                      widget.onSaveGuestBrain!();
                    },
                  ),
                ],
              ),
            ),
            const SizedBox(height: 16),
          ],
          Text(
            'EDIT PERSONAL PROFILE',
            style: UiType.textStyle(
              11.5,
              weight: FontWeight.w700,
              color: c.textMuted,
              letterSpacing: 0.6,
            ),
          ),
          const SizedBox(height: 10),
          LayoutBuilder(
            builder: (context, constraints) {
              if (constraints.maxWidth < 460) {
                return Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    _LabeledInput(
                      fieldKey: const ValueKey('personal-profile-name-input'),
                      label: 'Display name',
                      controller: _displayNameCtrl,
                      hint: 'Your name',
                      onChanged: (_) => _updateState(() {}),
                    ),
                    const SizedBox(height: 12),
                    _LabeledInput(
                      fieldKey: const ValueKey('personal-profile-handle-input'),
                      label: 'Public @handle',
                      controller: _handleCtrl,
                      hint: 'handle',
                      prefixText: '@',
                      onChanged: (_) => _updateState(() {}),
                    ),
                  ],
                );
              }
              return Row(
                children: [
                  Expanded(
                    child: _LabeledInput(
                      fieldKey: const ValueKey('personal-profile-name-input'),
                      label: 'Display name',
                      controller: _displayNameCtrl,
                      hint: 'Your name',
                      onChanged: (_) => _updateState(() {}),
                    ),
                  ),
                  const SizedBox(width: 12),
                  Expanded(
                    child: _LabeledInput(
                      fieldKey: const ValueKey('personal-profile-handle-input'),
                      label: 'Public @handle',
                      controller: _handleCtrl,
                      hint: 'handle',
                      prefixText: '@',
                      onChanged: (_) => _updateState(() {}),
                    ),
                  ),
                ],
              );
            },
          ),
          const SizedBox(height: 12),
          Row(
            crossAxisAlignment: CrossAxisAlignment.end,
            children: [
              Expanded(
                child: _LabeledInput(
                  fieldKey: const ValueKey('personal-profile-avatar-input'),
                  label: 'Profile picture (HTTPS URL or uploaded photo)',
                  controller: _avatarUrlCtrl,
                  hint: 'https://…',
                  onChanged: (_) => _updateState(() {}),
                ),
              ),
              const SizedBox(width: 8),
              UiMixButton.preset(
                key: const ValueKey('personal-profile-choose-photo-btn'),
                label: 'Upload photo',
                iconData: LucideIcons.upload,
                style: UiMixButtonStyle.secondary,
                compact: true,
                allowEllipsis: false,
                onPressed: _pickAvatarPhoto,
              ),
            ],
          ),
          const SizedBox(height: 12),
          _LabeledInput(
            fieldKey: const ValueKey('personal-profile-bio-input'),
            label: 'Bio',
            controller: _bioCtrl,
            hint: 'Tell friends and collaborators who you are…',
            maxLines: 3,
          ),
          const SizedBox(height: 12),
          Align(
            alignment: Alignment.centerRight,
            child: UiMixButton.preset(
              key: const ValueKey('personal-profile-save-btn'),
              label: _savingProfile ? 'Saving…' : 'Save profile',
              iconData: LucideIcons.check,
              style: UiMixButtonStyle.primary,
              loading: _savingProfile,
              allowEllipsis: false,
              onPressed: _savingProfile || widget.profileClient == null
                  ? null
                  : _saveProfile,
            ),
          ),
          const SizedBox(height: 20),
          Divider(height: 1, color: c.borderHairline),
          const SizedBox(height: 16),
          LayoutBuilder(
            builder: (context, constraints) {
              final cols = constraints.maxWidth >= 460 ? 3 : 1;
              const gap = 10.0;
              final tileW = (constraints.maxWidth - gap * (cols - 1)) / cols;
              return Wrap(
                spacing: gap,
                runSpacing: gap,
                children: [
                  SizedBox(
                    width: tileW,
                    child: UiMetricTile(
                      tileId: 'profile-friends',
                      appId: 'friends',
                      title: 'Connected Friends',
                      value: '${_friendsDir.friends.length}',
                      statusLabel: _friendsDir.incomingRequests.isNotEmpty
                          ? '${_friendsDir.incomingRequests.length} pending'
                          : 'Active',
                      statusTone: _friendsDir.incomingRequests.isNotEmpty
                          ? TagTone.working
                          : TagTone.done,
                    ),
                  ),
                  SizedBox(
                    width: tileW,
                    child: UiMetricTile(
                      tileId: 'profile-posts',
                      appId: 'post',
                      title: 'Brain Posts',
                      value: '${_ownPosts.length}',
                      delta: '${_friendPosts.length} from friends',
                    ),
                  ),
                  SizedBox(
                    width: tileW,
                    child: UiMetricTile(
                      tileId: 'profile-custody',
                      appId: 'vault',
                      title: 'Identity Custody',
                      value: isGuest ? 'Temp' : '100%',
                      statusLabel: isGuest ? 'Guest RAM' : 'Verified',
                      statusTone: isGuest ? TagTone.working : TagTone.done,
                    ),
                  ),
                ],
              );
            },
          ),
          const SizedBox(height: 18),
          Text(
            'VERIFIED ACCOUNT & BRAIN INFORMATION',
            style: UiType.textStyle(
              11.5,
              weight: FontWeight.w600,
              color: c.textSubtle,
            ),
          ),
          const SizedBox(height: 10),
          Container(
            decoration: BoxDecoration(
              color: c.surfaceSunk,
              borderRadius: BorderRadius.circular(t.card),
              border: Border.all(color: c.borderHairline),
            ),
            child: Column(
              children: [
                _InfoFactRow(
                  label: 'Email',
                  value: (email != null && email.isNotEmpty)
                      ? email
                      : 'Local brain session (no external email)',
                ),
                Divider(height: 1, color: c.borderHairline),
                _InfoFactRow(label: 'Account ID', value: accountId),
                Divider(height: 1, color: c.borderHairline),
                _InfoFactRow(label: 'Active Brain ID', value: brainId),
                Divider(height: 1, color: c.borderHairline),
                _InfoFactRow(label: 'Authentication', value: authSummary),
                Divider(height: 1, color: c.borderHairline),
                _InfoFactRow(
                  label: 'Public Profile Page',
                  value: _profile.handle.isEmpty
                      ? 'Set a public @handle above'
                      : '/@${_profile.handle}  (also /${_profile.handle})',
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }
}
