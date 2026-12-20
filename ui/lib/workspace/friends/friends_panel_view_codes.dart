part of 'friends_panel_view.dart';

extension _FriendsPanelViewHeaderAndCodes on _FriendsPanelViewState {
  Widget _buildHeader(BuildContext context, bool compact) {
    final c = UiColors.of(context);
    final ownHandle = _controller.directory.ownHandle;
    return Wrap(
      alignment: WrapAlignment.spaceBetween,
      crossAxisAlignment: WrapCrossAlignment.center,
      spacing: 16,
      runSpacing: 12,
      children: [
        ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 460),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            mainAxisSize: MainAxisSize.min,
            children: [
              Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  Text(
                    'Friends',
                    style: UiType.displayStyle(
                      28,
                      weight: FontWeight.w800,
                      color: c.textStrong,
                    ),
                  ),
                  if (ownHandle.isNotEmpty) ...[
                    const SizedBox(width: 10),
                    Semantics(
                      label: 'View & edit your profile & posts',
                      button: true,
                      child: NakedButton(
                        key: const ValueKey('friends-own-handle-pill'),
                        onPressed: () => _openMyProfile(context),
                        child: Container(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 8,
                            vertical: 3,
                          ),
                          decoration: BoxDecoration(
                            color: c.surfaceSunk,
                            borderRadius: BorderRadius.circular(UiRadius.xs),
                            border: Border.all(color: c.borderHairline),
                          ),
                          child: Text(
                            '@$ownHandle',
                            style: UiType.tabularStyle(
                              12,
                              weight: FontWeight.w600,
                              color: c.accent,
                            ),
                          ),
                        ),
                      ),
                    ),
                  ],
                ],
              ),
              const SizedBox(height: 4),
              Text(
                'End-to-end encrypted messaging and calls across brains.',
                style: UiType.textStyle(14, color: c.textMuted, height: 1.4),
              ),
            ],
          ),
        ),
        Wrap(
          spacing: 8,
          runSpacing: 8,
          crossAxisAlignment: WrapCrossAlignment.center,
          children: [
            UiMixIconButton(
              key: const ValueKey('friends-search-toggle'),
              icon: LucideIcons.search,
              tooltip: _searchOpen ? 'Hide search' : 'Search friends',
              onPressed: () {
                // ignore: invalid_use_of_protected_member
                setState(() {
                  _searchOpen = !_searchOpen;
                  if (!_searchOpen) {
                    _searchCtrl.clear();
                    _searchQuery = '';
                  }
                });
              },
            ),
            UiMixIconButton(
              key: const ValueKey('friends-refresh-btn'),
              icon: LucideIcons.refreshCw,
              tooltip: 'Refresh friends',
              onPressed: _controller.loading
                  ? null
                  : () => unawaited(_controller.refresh()),
            ),
            UiMixButton.preset(
              key: const ValueKey('friends-my-profile-btn'),
              label: 'My Profile & Posts',
              iconData: LucideIcons.userRound,
              style: UiMixButtonStyle.secondary,
              compact: compact,
              onPressed: () => _openMyProfile(context),
            ),
            UiMixButton.preset(
              key: const ValueKey('friends-code-btn'),
              label: 'Friend code',
              iconData: LucideIcons.keyRound,
              style: UiMixButtonStyle.secondary,
              compact: compact,
              onPressed: () => unawaited(
                showShareFriendCodeSheet(context, controller: _controller),
              ),
            ),
            UiMixButton.preset(
              key: const ValueKey('friends-add-btn'),
              label: 'Add friend',
              iconData: LucideIcons.userPlus,
              style: UiMixButtonStyle.primary,
              compact: compact,
              onPressed: () => unawaited(
                showAddFriendSheet(context, controller: _controller),
              ),
            ),
          ],
        ),
      ],
    );
  }

  Widget _buildCodesTab(BuildContext context, bool compact) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final codes = _controller.activeCodes;

    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        _GroupHeading(title: 'Share a 15-minute code', count: codes.length),
        Container(
          padding: const EdgeInsets.all(18),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(tokens.card),
            border: Border.all(color: c.borderHairline),
          ),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Wrap(
                alignment: WrapAlignment.spaceBetween,
                crossAxisAlignment: WrapCrossAlignment.center,
                spacing: 12,
                runSpacing: 10,
                children: [
                  ConstrainedBox(
                    constraints: const BoxConstraints(maxWidth: 440),
                    child: Text(
                      'Generate a single-use code that expires in 15 minutes. No @handle required.',
                      style: UiType.textStyle(
                        13.5,
                        color: c.textMuted,
                        height: 1.4,
                      ),
                    ),
                  ),
                  UiMixButton.preset(
                    key: const ValueKey('codes-tab-generate-btn'),
                    label: _controller.mutating
                        ? 'Generating…'
                        : 'Generate 15-min code',
                    iconData: LucideIcons.keyRound,
                    style: UiMixButtonStyle.primary,
                    compact: compact,
                    onPressed: _controller.mutating
                        ? null
                        : () => unawaited(_controller.mintShortCode()),
                  ),
                ],
              ),
              if (codes.isNotEmpty) ...[
                const SizedBox(height: 14),
                for (var i = 0; i < codes.length; i++) ...[
                  if (i > 0) const SizedBox(height: 10),
                  _ActiveCodeCard(
                    code: codes[i],
                    remainingText: _controller.formatRemaining(codes[i]),
                    copied: _copiedCode == codes[i].code,
                    busy: _controller.mutating,
                    onCopy: () => unawaited(_copyCode(codes[i].code)),
                    onRevoke: () =>
                        unawaited(_controller.revokeCode(codes[i].code)),
                  ),
                ],
              ],
            ],
          ),
        ),
        const SizedBox(height: 20),
        const _GroupHeading(title: 'Redeem a code'),
        Container(
          padding: const EdgeInsets.all(18),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(tokens.card),
            border: Border.all(color: c.borderHairline),
          ),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Text(
                'Have a code from someone else? Paste it below to connect immediately.',
                style: UiType.textStyle(13.5, color: c.textMuted, height: 1.4),
              ),
              const SizedBox(height: 12),
              Row(
                children: [
                  Expanded(
                    child: UiMixField(
                      key: const ValueKey('codes-tab-redeem-field'),
                      label: '',
                      controller: _inlineRedeemCtrl,
                      placeholder: 'ABCD-EFGH-JKMN',
                      onChanged: (_) {
                        if (_inlineRedeemError != null) {
                          // ignore: invalid_use_of_protected_member
                          setState(() => _inlineRedeemError = null);
                        }
                      },
                      onSubmitted: (_) => unawaited(_redeemInline()),
                    ),
                  ),
                  const SizedBox(width: 8),
                  UiMixButton.preset(
                    key: const ValueKey('codes-tab-redeem-btn'),
                    label: _controller.mutating ? 'Connecting…' : 'Connect',
                    style: UiMixButtonStyle.primary,
                    onPressed: _controller.mutating
                        ? null
                        : () => unawaited(_redeemInline()),
                  ),
                ],
              ),
              if (_inlineRedeemError != null) ...[
                const SizedBox(height: 8),
                Text(
                  _inlineRedeemError!,
                  style: UiType.textStyle(
                    12.5,
                    weight: FontWeight.w500,
                    color: c.error,
                  ),
                ),
              ],
            ],
          ),
        ),
      ],
    );
  }
}
