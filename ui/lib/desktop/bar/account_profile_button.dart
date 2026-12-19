import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

/// Account chip & popover button mounted in `OsBar`.
///
/// Renders:
/// - **OS Bar Trigger**: User profile photo (or 2-letter initials fallback via
///   [UiAvatar]) + truncated display name for authenticated sessions, or a
///   compact `Guest` chip for Day-0 ephemeral sessions.
/// - **Account Popover**:
///   - Identity header with avatar, display name, email, and residency status
///     (`Personal Brain · Saved` vs `Guest Brain · Temp RAM` + `Save My Brain →`).
///   - Real workspace/brain switcher **only** when the signed-in user belongs
///     to multiple brains (`brains.length > 1`).
///   - Quick actions: `Settings`, `Vault & API keys`, `Command Palette (⌘K)`,
///     `Download Apps`, and `Sign out` (or `Sign in` for guests).
class AccountProfileButton extends StatefulWidget {
  const AccountProfileButton({
    super.key,
    this.displayName,
    this.email,
    this.avatarUrl,
    this.principalId,
    this.activeBrainId,
    this.isGuest = false,
    this.loadBrains,
    this.onSelectBrain,
    required this.onOpenSettings,
    required this.onOpenApiKeys,
    required this.onOpenPalette,
    this.onOpenProfile,
    this.onDownloadApps,
    this.onSaveBrain,
    this.onSignOut,
  });

  final String? displayName;
  final String? email;
  final String? avatarUrl;
  final String? principalId;
  final String? activeBrainId;
  final bool isGuest;
  final Future<List<BrainEntry>> Function()? loadBrains;
  final Future<void> Function(String brainId)? onSelectBrain;
  final VoidCallback onOpenSettings;
  final VoidCallback onOpenApiKeys;
  final VoidCallback onOpenPalette;
  final VoidCallback? onOpenProfile;
  final VoidCallback? onDownloadApps;
  final VoidCallback? onSaveBrain;
  final VoidCallback? onSignOut;

  @override
  State<AccountProfileButton> createState() => _AccountProfileButtonState();
}

class _AccountProfileButtonState extends State<AccountProfileButton> {
  final MenuController _menuController = MenuController();
  bool _hovered = false;
  List<BrainEntry>? _brains;
  bool _loadingBrains = false;

  String get _resolvedName {
    if (widget.isGuest) return 'Guest';
    final name = widget.displayName?.trim();
    if (name != null && name.isNotEmpty && !name.startsWith('ext-')) {
      return name;
    }
    final mail = widget.email?.trim();
    if (mail != null && mail.isNotEmpty) {
      final at = mail.indexOf('@');
      return at > 0 ? mail.substring(0, at) : mail;
    }
    final principal = widget.principalId?.trim();
    if (principal != null &&
        principal.isNotEmpty &&
        !principal.startsWith('ext-') &&
        !principal.startsWith('try-')) {
      return principal;
    }
    return 'Account';
  }

  String get _shortChipLabel {
    final full = _resolvedName;
    final space = full.indexOf(' ');
    final first = space > 0 ? full.substring(0, space) : full;
    return first.length > 16 ? '${first.substring(0, 15)}…' : first;
  }

  Future<void> _refreshBrainsIfNeeded() async {
    if (widget.isGuest || widget.loadBrains == null || _loadingBrains) return;
    setState(() => _loadingBrains = true);
    try {
      final loaded = await widget.loadBrains!();
      if (mounted) {
        setState(() {
          _brains = loaded;
          _loadingBrains = false;
        });
      }
    } catch (_) {
      if (mounted) {
        setState(() => _loadingBrains = false);
      }
    }
  }

  void _toggleMenu() {
    if (_menuController.isOpen) {
      _menuController.close();
    } else {
      _menuController.open();
      unawaited(_refreshBrainsIfNeeded());
    }
  }

  void _closeAndRun(VoidCallback? action) {
    _menuController.close();
    action?.call();
  }

  @override
  Widget build(BuildContext context) {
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
              label: _formatBrainLabel(brain),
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
            onEnter: (_) => setState(() => _hovered = true),
            onExit: (_) => setState(() => _hovered = false),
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

  static String _formatBrainLabel(BrainEntry entry) {
    if (entry.kind != BrainKind.circle) {
      return 'Personal Brain';
    }
    final id = entry.id;
    final shortId = id.length > 14 ? '${id.substring(0, 12)}…' : id;
    return 'Circle ($shortId)';
  }
}

class _AccountMenuActionRow extends StatefulWidget {
  const _AccountMenuActionRow({
    this.itemKey,
    required this.icon,
    required this.label,
    required this.onTap,
    this.trailingIcon,
    this.shortcut,
    this.destructive = false,
    this.accent = false,
  });

  final Key? itemKey;
  final IconData icon;
  final String label;
  final VoidCallback onTap;
  final IconData? trailingIcon;
  final String? shortcut;
  final bool destructive;
  final bool accent;

  @override
  State<_AccountMenuActionRow> createState() => _AccountMenuActionRowState();
}

class _AccountMenuActionRowState extends State<_AccountMenuActionRow> {
  bool _hovered = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final t = UiTokens.of(context);
    final fg = widget.destructive
        ? c.error
        : (widget.accent ? c.accent : c.textStrong);
    final iconColor = widget.destructive
        ? c.error
        : (widget.accent ? c.accent : c.textMuted);

    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 1),
      child: MouseRegion(
        cursor: SystemMouseCursors.click,
        onEnter: (_) => setState(() => _hovered = true),
        onExit: (_) => setState(() => _hovered = false),
        child: GestureDetector(
          key: widget.itemKey,
          behavior: HitTestBehavior.opaque,
          onTap: widget.onTap,
          child: Container(
            width: 256,
            padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 7),
            decoration: BoxDecoration(
              color: _hovered ? c.hoverOverlay : UiColors.transparent,
              borderRadius: BorderRadius.circular(t.sm),
            ),
            child: Row(
              children: [
                Icon(widget.icon, size: 15, color: iconColor),
                const SizedBox(width: 9),
                Expanded(
                  child: Text(
                    widget.label,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      12.5,
                      weight: widget.accent || widget.destructive
                          ? FontWeight.w600
                          : FontWeight.w500,
                      color: fg,
                    ),
                  ),
                ),
                if (widget.shortcut != null)
                  UiKeyCap.flat(widget.shortcut!)
                else if (widget.trailingIcon != null)
                  Icon(widget.trailingIcon, size: 14, color: c.accent),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
