import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

part 'account_profile_button_menu.dart';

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

  void _update(VoidCallback fn) => setState(fn);

  @override
  Widget build(BuildContext context) => _buildProfileButton(context);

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
