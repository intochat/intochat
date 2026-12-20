part of '../desktop_overlays.dart';

class _DockContextMenu extends StatelessWidget {
  const _DockContextMenu({
    required this.appId,
    this.appTitle,
    required this.isPinned,
    required this.appWindows,
    required this.onFocusWindow,
    required this.onNewWindow,
    required this.onTogglePin,
    required this.onOpenSettings,
    required this.onQuit,
  });

  final String appId;
  final String? appTitle;
  final bool isPinned;
  final List<DesktopWindowSummary> appWindows;
  final ValueChanged<String> onFocusWindow;
  final VoidCallback onNewWindow;
  final VoidCallback onTogglePin;
  final VoidCallback onOpenSettings;
  final VoidCallback onQuit;

  String get _appName {
    final custom = appTitle?.trim();
    if (custom != null && custom.isNotEmpty) return custom;
    return IcAppIcon.humanizeAppTitle(appId);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      mainAxisSize: MainAxisSize.min,
      children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(8, 4, 8, 6),
          child: Row(
            children: [
              IcAppIcon(appId: appId, size: 18),
              const SizedBox(width: 8),
              Expanded(
                child: Text(
                  _appName,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    12.5,
                    weight: FontWeight.w700,
                    color: c.textStrong,
                  ),
                ),
              ),
            ],
          ),
        ),
        if (appWindows.isNotEmpty) ...[
          for (final w in appWindows)
            _PopoverItem(
              icon: LucideIcons.appWindow,
              label: w.title,
              onTap: () => onFocusWindow(w.windowId),
            ),
          const _PopoverDivider(),
        ],
        _PopoverItem(
          key: const ValueKey('dock-menu-new-window'),
          icon: LucideIcons.plus,
          label: 'New window',
          onTap: onNewWindow,
        ),
        _PopoverItem(
          key: const ValueKey('dock-menu-pin'),
          icon: isPinned ? LucideIcons.pinOff : LucideIcons.pin,
          label: isPinned ? 'Unpin from Dock' : 'Pin to Dock',
          onTap: onTogglePin,
        ),
        _PopoverItem(
          key: const ValueKey('dock-menu-settings'),
          icon: LucideIcons.slidersHorizontal,
          label: 'App settings…',
          onTap: onOpenSettings,
        ),
        if (appWindows.isNotEmpty) ...[
          const _PopoverDivider(),
          _PopoverItem(
            key: const ValueKey('dock-menu-quit'),
            icon: LucideIcons.x,
            label: 'Quit $_appName',
            danger: true,
            onTap: onQuit,
          ),
        ],
      ],
    );
  }
}

class _PopoverDivider extends StatelessWidget {
  const _PopoverDivider();

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      height: 1,
      margin: const EdgeInsets.symmetric(vertical: 6),
      color: c.borderHairline,
    );
  }
}

class _PopoverItem extends StatefulWidget {
  const _PopoverItem({
    super.key,
    required this.icon,
    required this.label,
    required this.onTap,
    this.trailing,
    this.danger = false,
  });

  final IconData icon;
  final String label;
  final VoidCallback onTap;
  final String? trailing;
  final bool danger;

  @override
  State<_PopoverItem> createState() => _PopoverItemState();
}

class _PopoverItemState extends State<_PopoverItem> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final hoverBg = widget.danger ? c.error : c.hoverOverlay;
    final fg = widget.danger ? (_hover ? c.onAccent : c.error) : c.textStrong;
    final iconColor = widget.danger
        ? (_hover ? c.onAccent : c.error)
        : c.textMuted;
    return MouseRegion(
      cursor: SystemMouseCursors.click,
      onEnter: (_) => setState(() => _hover = true),
      onExit: (_) => setState(() => _hover = false),
      child: GestureDetector(
        behavior: HitTestBehavior.opaque,
        onTap: widget.onTap,
        child: Container(
          height: 32,
          padding: const EdgeInsets.symmetric(horizontal: 10),
          decoration: BoxDecoration(
            color: _hover ? hoverBg : UiColors.transparent,
            borderRadius: BorderRadius.circular(tokens.xs),
          ),
          child: Row(
            children: [
              Icon(widget.icon, size: 15, color: iconColor),
              const SizedBox(width: 9),
              Expanded(
                child: Text(
                  widget.label,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    13,
                    weight: FontWeight.w500,
                    color: fg,
                  ),
                ),
              ),
              if (widget.trailing != null)
                Text(
                  widget.trailing!,
                  style: UiType.textStyle(12, color: c.textMuted),
                ),
            ],
          ),
        ),
      ),
    );
  }
}

class _PopoverRow extends StatefulWidget {
  const _PopoverRow({super.key, required this.child, required this.onTap});

  final Widget child;
  final VoidCallback onTap;

  @override
  State<_PopoverRow> createState() => _PopoverRowState();
}

class _PopoverRowState extends State<_PopoverRow> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return MouseRegion(
      cursor: SystemMouseCursors.click,
      onEnter: (_) => setState(() => _hover = true),
      onExit: (_) => setState(() => _hover = false),
      child: GestureDetector(
        behavior: HitTestBehavior.opaque,
        onTap: widget.onTap,
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
          decoration: BoxDecoration(
            color: _hover ? c.hoverOverlay : UiColors.transparent,
            borderRadius: BorderRadius.circular(UiTokens.of(context).sm),
          ),
          child: widget.child,
        ),
      ),
    );
  }
}
