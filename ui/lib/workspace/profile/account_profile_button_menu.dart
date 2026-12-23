part of 'account_profile_button.dart';

extension _AccountProfileButtonView on _AccountProfileButtonState {
  Widget _buildProfileButton(BuildContext context) {
    final c = UiColors.of(context);
    final t = UiTokens.of(context);
    final name = _resolvedName;
    final email = widget.email?.trim();
    final hasEmail = email != null && email.isNotEmpty;
    final hasCircleBrain =
        _brains != null && _brains!.any((b) => b.kind == BrainKind.circle);
    final multiBrains =
        (_brains != null && _brains!.length > 1 && hasCircleBrain)
        ? _brains!
        : const <BrainEntry>[];

    return MenuAnchor(
      controller: _menuController,
      alignmentOffset: const Offset(0, 6),
      style: MenuStyle(
        backgroundColor: WidgetStatePropertyAll(c.chrome),
        surfaceTintColor: const WidgetStatePropertyAll(UiColors.transparent),
        elevation: const WidgetStatePropertyAll(12),
        padding: const WidgetStatePropertyAll(
          EdgeInsets.symmetric(vertical: 6),
        ),
        shape: WidgetStatePropertyAll(
          RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(t.card),
            side: BorderSide(color: c.chromeBorder),
          ),
        ),
      ),
      menuChildren: [
        SizedBox(
          width: 268,
          child: Padding(
            padding: const EdgeInsets.fromLTRB(12, 8, 12, 10),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              mainAxisSize: MainAxisSize.min,
              children: [
                MouseRegion(
                  cursor: widget.onOpenProfile != null
                      ? SystemMouseCursors.click
                      : SystemMouseCursors.basic,
                  child: GestureDetector(
                    key: const ValueKey('account-popover-header-profile'),
                    behavior: HitTestBehavior.opaque,
                    onTap: widget.onOpenProfile != null
                        ? () => _closeAndRun(widget.onOpenProfile)
                        : null,
                    child: Row(
                      children: [
                        UiAvatar(
                          key: const ValueKey('account-popover-avatar'),
                          name: name,
                          imageUrl: widget.isGuest ? null : widget.avatarUrl,
                          size: 36,
                        ),
                        const SizedBox(width: 10),
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              Text(
                                name,
                                key: const ValueKey('account-popover-name'),
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                                style: UiType.textStyle(
                                  13,
                                  weight: FontWeight.w600,
                                  color: c.textStrong,
                                ),
                              ),
                              if (hasEmail && !widget.isGuest) ...[
                                const SizedBox(height: 1),
                                Text(
                                  email,
                                  key: const ValueKey('account-popover-email'),
                                  maxLines: 1,
                                  overflow: TextOverflow.ellipsis,
                                  style: UiType.textStyle(
                                    11.5,
                                    color: c.textMuted,
                                  ),
                                ),
                              ] else if (widget.onOpenProfile != null) ...[
                                const SizedBox(height: 1),
                                Text(
                                  'View & edit personal profile →',
                                  style: UiType.textStyle(
                                    11.5,
                                    color: c.accent,
                                  ),
                                ),
                              ],
                            ],
                          ),
                        ),
                        if (widget.onOpenProfile != null)
                          Icon(
                            LucideIcons.chevronRight,
                            size: 14,
                            color: c.textMuted,
                          ),
                      ],
                    ),
                  ),
                ),
                const SizedBox(height: 10),
                Container(
                  key: const ValueKey('account-popover-residency'),
                  padding: const EdgeInsets.symmetric(
                    horizontal: 8,
                    vertical: 5,
                  ),
                  decoration: BoxDecoration(
                    color: c.surfaceSunk,
                    borderRadius: BorderRadius.circular(t.sm),
                    border: Border.all(color: c.borderHairline),
                  ),
                  child: Row(
                    children: [
                      Icon(
                        widget.isGuest
                            ? LucideIcons.clock
                            : LucideIcons.shieldCheck,
                        size: 13,
                        color: widget.isGuest ? c.working : c.done,
                      ),
                      const SizedBox(width: 6),
                      Expanded(
                        child: Text(
                          widget.isGuest
                              ? 'Guest Brain · Temp RAM'
                              : 'Personal Brain · Saved',
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: UiType.textStyle(
                            11.5,
                            weight: FontWeight.w500,
                            color: c.textBody,
                          ),
                        ),
                      ),
                      if (widget.isGuest && widget.onSaveBrain != null)
                        GestureDetector(
                          key: const ValueKey('account-popover-save-brain'),
                          onTap: () => _closeAndRun(widget.onSaveBrain),
                          child: MouseRegion(
                            cursor: SystemMouseCursors.click,
                            child: Text(
                              'Save →',
                              style: UiType.textStyle(
                                11.5,
                                weight: FontWeight.w600,
                                color: c.accent,
                              ),
                            ),
                          ),
                        ),
                    ],
                  ),
                ),
              ],
            ),
          ),
        ),
        Divider(height: 1, thickness: 1, color: c.borderHairline),
        if (multiBrains.isNotEmpty && widget.onSelectBrain != null) ...[
          Padding(
            padding: const EdgeInsets.fromLTRB(12, 8, 12, 4),
            child: Text(
              'WORKSPACES',
              style: UiType.textStyle(
                11.5,
                weight: FontWeight.w600,
                color: c.textMuted,
              ),
            ),
          ),
          for (final brain in multiBrains)
            _AccountMenuActionRow(
              itemKey: ValueKey('account-brain:${brain.id}'),
              icon: brain.kind == BrainKind.circle
                  ? LucideIcons.users
                  : LucideIcons.brain,
              label: _AccountProfileButtonState._formatBrainLabel(brain),
              trailingIcon: brain.id == widget.activeBrainId
                  ? LucideIcons.check
                  : null,
              onTap: () {
                _menuController.close();
                if (brain.id != widget.activeBrainId) {
                  unawaited(widget.onSelectBrain!(brain.id));
                }
              },
            ),
          Divider(height: 9, thickness: 1, color: c.borderHairline),
        ],
        if (widget.onOpenProfile != null)
          _AccountMenuActionRow(
            itemKey: const ValueKey('account-menu-profile'),
            icon: LucideIcons.userRound,
            label: 'Personal Profile & Posts',
            onTap: () => _closeAndRun(widget.onOpenProfile),
          ),
        _AccountMenuActionRow(
          itemKey: const ValueKey('account-menu-settings'),
          icon: LucideIcons.settings,
          label: 'Settings',
          shortcut: '⌘,',
          onTap: () => _closeAndRun(widget.onOpenSettings),
        ),
        _AccountMenuActionRow(
          itemKey: const ValueKey('account-menu-api-keys'),
          icon: LucideIcons.keyRound,
          label: 'Vault & API keys',
          onTap: () => _closeAndRun(widget.onOpenApiKeys),
        ),
        _AccountMenuActionRow(
          itemKey: const ValueKey('account-menu-palette'),
          icon: LucideIcons.command,
          label: 'Command Palette',
          shortcut: '⌘K',
          onTap: () => _closeAndRun(widget.onOpenPalette),
        ),
        if (widget.onDownloadApps != null)
          _AccountMenuActionRow(
            itemKey: const ValueKey('account-menu-downloads'),
            icon: LucideIcons.download,
            label: 'Download Desktop & Mobile Apps',
            onTap: () => _closeAndRun(widget.onDownloadApps),
          ),
        if (widget.isGuest && widget.onSaveBrain != null) ...[
          Divider(height: 9, thickness: 1, color: c.borderHairline),
          _AccountMenuActionRow(
            itemKey: const ValueKey('account-menu-sign-in'),
            icon: LucideIcons.logIn,
            label: 'Sign in / Save My Brain',
            accent: true,
            onTap: () => _closeAndRun(widget.onSaveBrain),
          ),
        ] else if (!widget.isGuest && widget.onSignOut != null) ...[
          Divider(height: 9, thickness: 1, color: c.borderHairline),
          _AccountMenuActionRow(
            itemKey: const ValueKey('account-menu-sign-out'),
            icon: LucideIcons.logOut,
            label: 'Sign out',
            destructive: true,
            onTap: () => _closeAndRun(widget.onSignOut),
          ),
        ],
      ],
      child: Semantics(
        button: true,
        label: 'Account',
        child: Tooltip(
          message: 'Account',
          child: MouseRegion(
            cursor: SystemMouseCursors.click,
            onEnter: (_) => _update(() => _hovered = true),
            onExit: (_) => _update(() => _hovered = false),
            child: GestureDetector(
              key: const ValueKey('os-bar-account-chip'),
              behavior: HitTestBehavior.opaque,
              onTap: _toggleMenu,
              child: AnimatedContainer(
                duration: UiMotion.effectiveDuration(context, t.fast),
                height: t.osBarBtnHeight,
                padding: EdgeInsets.fromLTRB(widget.isGuest ? 10 : 6, 4, 10, 4),
                decoration: BoxDecoration(
                  color: _hovered || _menuController.isOpen
                      ? c.barHoverOverlay
                      : UiColors.transparent,
                  borderRadius: BorderRadius.circular(t.sm),
                  border: !widget.isGuest
                      ? Border.all(color: c.borderHairline)
                      : null,
                ),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    if (widget.isGuest)
                      Icon(LucideIcons.user, size: 16, color: c.textMuted)
                    else ...[
                      UiAvatar(
                        key: const ValueKey('os-bar-account-avatar'),
                        name: name,
                        imageUrl: widget.avatarUrl,
                        size: 22,
                      ),
                      const SizedBox(width: 6),
                      Text(
                        _shortChipLabel,
                        key: const ValueKey('os-bar-account-label'),
                        style: UiType.textStyle(
                          12.5,
                          weight: FontWeight.w600,
                          color: c.textStrong,
                        ),
                      ),
                    ],
                  ],
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}
