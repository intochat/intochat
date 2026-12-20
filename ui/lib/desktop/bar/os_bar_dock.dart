part of 'os_bar.dart';

class _PinnedInoBarButton extends StatefulWidget {
  const _PinnedInoBarButton({
    super.key,
    required this.presence,
    required this.focused,
    required this.onSummon,
    this.onHoldToTalkChanged,
  });

  final PresenceState presence;
  final bool focused;
  final VoidCallback onSummon;
  final ValueChanged<bool>? onHoldToTalkChanged;

  @override
  State<_PinnedInoBarButton> createState() => _PinnedInoBarButtonState();
}

class _PinnedInoBarButtonState extends State<_PinnedInoBarButton> {
  bool _hover = false;
  bool _talking = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final active = widget.focused || _talking;

    final osBar = context.findAncestorWidgetOfExactType<OsBar>();
    final swarmFocused =
        osBar?.focusedAppId == 'app.swarm' || osBar?.focusedAppId == 'swarm';
    final swarmWorking =
        (osBar?.workingAppIds.contains('app.swarm') ?? false) ||
        (osBar?.workingAppIds.contains('swarm') ?? false);

    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        Tooltip(
          message: _talking
              ? 'Listening… release to send'
              : 'Ask Ino (click to open · hold to talk)',
          child: MouseRegion(
            cursor: SystemMouseCursors.click,
            onEnter: (_) => setState(() => _hover = true),
            onExit: (_) => setState(() => _hover = false),
            child: GestureDetector(
              behavior: HitTestBehavior.opaque,
              onTap: widget.onSummon,
              onLongPressStart: (_) {
                setState(() => _talking = true);
                widget.onHoldToTalkChanged?.call(true);
              },
              onLongPressEnd: (_) {
                setState(() => _talking = false);
                widget.onHoldToTalkChanged?.call(false);
              },
              onLongPressCancel: () {
                if (_talking) {
                  setState(() => _talking = false);
                  widget.onHoldToTalkChanged?.call(false);
                }
              },
              child: AnimatedContainer(
                duration: UiMotion.effectiveDuration(context, tokens.fast),
                height: 32,
                padding: const EdgeInsets.symmetric(horizontal: 10),
                decoration: BoxDecoration(
                  color: _talking
                      ? c.accent.withValues(alpha: 0.22)
                      : active
                      ? c.accentTint
                      : _hover
                      ? c.surfaceSunk
                      : UiColors.transparent,
                  borderRadius: BorderRadius.circular(tokens.pill),
                  border: Border.all(
                    color: _talking || active
                        ? c.accent.withValues(alpha: 0.55)
                        : c.borderHairline,
                  ),
                ),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    LivingMascot(
                      state: _talking
                          ? PresenceState.listening
                          : widget.presence,
                      size: 18,
                    ),
                    const SizedBox(width: 6),
                    Text(
                      _talking ? 'Listening…' : 'Ino',
                      style: UiType.textStyle(
                        12.5,
                        weight: FontWeight.w600,
                        color: _talking || active ? c.textStrong : c.textBody,
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ),
        ),
        const SizedBox(width: 4),
        _SwarmActivityPill(
          focused: swarmFocused,
          working: swarmWorking,
          onTap: () => osBar?.onLaunchApp?.call('app.swarm'),
        ),
      ],
    );
  }
}

class _SwarmActivityPill extends StatefulWidget {
  const _SwarmActivityPill({
    required this.focused,
    required this.working,
    required this.onTap,
  });

  final bool focused;
  final bool working;
  final VoidCallback onTap;

  @override
  State<_SwarmActivityPill> createState() => _SwarmActivityPillState();
}

class _SwarmActivityPillState extends State<_SwarmActivityPill> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final active = widget.focused || widget.working;

    return Tooltip(
      message: widget.working
          ? 'Swarm Orchestration (active)'
          : 'Open Swarm Orchestration',
      child: MouseRegion(
        cursor: SystemMouseCursors.click,
        onEnter: (_) => setState(() => _hover = true),
        onExit: (_) => setState(() => _hover = false),
        child: GestureDetector(
          key: const ValueKey('os-bar-swarm-pill'),
          behavior: HitTestBehavior.opaque,
          onTap: widget.onTap,
          child: AnimatedContainer(
            duration: UiMotion.effectiveDuration(context, tokens.fast),
            height: 32,
            padding: const EdgeInsets.symmetric(horizontal: 10),
            decoration: BoxDecoration(
              color: active
                  ? c.accentTint
                  : _hover
                  ? c.surfaceSunk
                  : UiColors.transparent,
              borderRadius: BorderRadius.circular(tokens.pill),
              border: Border.all(
                color: active
                    ? c.accent.withValues(alpha: 0.55)
                    : c.borderHairline,
              ),
            ),
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                Icon(
                  LucideIcons.gitBranch,
                  size: 14,
                  color: widget.working
                      ? c.working
                      : (widget.focused ? c.accent : c.textBody),
                ),
                const SizedBox(width: 5),
                Text(
                  'Swarm',
                  style: UiType.textStyle(
                    12.5,
                    weight: FontWeight.w600,
                    color: active ? c.textStrong : c.textBody,
                  ),
                ),
                if (widget.working) ...[
                  const SizedBox(width: 5),
                  Container(
                    width: 6,
                    height: 6,
                    decoration: BoxDecoration(
                      color: c.working,
                      shape: BoxShape.circle,
                    ),
                  ),
                ],
              ],
            ),
          ),
        ),
      ),
    );
  }
}

class OsFloatingDock extends StatelessWidget {
  const OsFloatingDock({
    super.key,
    required this.apps,
    this.openAppIds = const {},
    this.workingAppIds = const {},
    this.focusedAppId,
    this.onLaunchApp,
    this.onSecondaryTapApp,
    this.onHoverTooltip,
  });

  final List<SmartAppTileSpec> apps;
  final Set<String> openAppIds;
  final Set<String> workingAppIds;
  final String? focusedAppId;
  final ValueChanged<String>? onLaunchApp;
  final void Function(String appId, Offset globalPos)? onSecondaryTapApp;
  final void Function(String? label, double anchorX)? onHoverTooltip;

  @override
  Widget build(BuildContext context) {
    final activeApps = apps
        .where((spec) => spec.id == 'ino' || openAppIds.contains(spec.id))
        .toList(growable: false);
    if (activeApps.isEmpty) return const SizedBox.shrink();
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return RepaintBoundary(
      key: const ValueKey('os-floating-dock'),
      child: ClipRRect(
        borderRadius: BorderRadius.circular(tokens.pill),
        child: BackdropFilter(
          filter: ImageFilter.blur(
            sigmaX: c.blurSigma > 0 ? c.blurSigma : 18,
            sigmaY: c.blurSigma > 0 ? c.blurSigma : 18,
          ),
          child: Container(
            height: tokens.osBarHeight,
            padding: const EdgeInsets.symmetric(horizontal: 10),
            decoration: BoxDecoration(
              color: c.chrome,
              borderRadius: BorderRadius.circular(tokens.pill),
              border: Border.all(
                color: c.isGlass ? c.specularBorder : c.chromeBorder,
              ),
              boxShadow: UiShadows.md(c),
            ),
            child: SingleChildScrollView(
              scrollDirection: Axis.horizontal,
              child: Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  for (final spec in activeApps)
                    _DockAppItem(
                      key: ValueKey('dock-item-${spec.id}'),
                      spec: spec,
                      isOpen: openAppIds.contains(spec.id),
                      isWorking: workingAppIds.contains(spec.id),
                      isFocused: focusedAppId == spec.id,
                      onTap: () => onLaunchApp?.call(spec.id),
                      onSecondaryTapDown: (d) =>
                          onSecondaryTapApp?.call(spec.id, d.globalPosition),
                      onHoverChange: (hover, globalX) => onHoverTooltip?.call(
                        hover ? spec.name : null,
                        globalX,
                      ),
                    ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }
}

class _DockAppItem extends StatefulWidget {
  const _DockAppItem({
    super.key,
    required this.spec,
    required this.isOpen,
    required this.isWorking,
    required this.isFocused,
    required this.onTap,
    this.onSecondaryTapDown,
    this.onHoverChange,
  });

  final SmartAppTileSpec spec;
  final bool isOpen;
  final bool isWorking;
  final bool isFocused;
  final VoidCallback onTap;
  final GestureTapDownCallback? onSecondaryTapDown;
  final void Function(bool hover, double globalX)? onHoverChange;

  @override
  State<_DockAppItem> createState() => _DockAppItemState();
}

class _DockAppItemState extends State<_DockAppItem> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final fast = UiMotion.effectiveDuration(context, tokens.fast);
    final slotSize = tokens.osDockSlot;
    final iconSize = tokens.osDockIcon;
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 2),
      child: MouseRegion(
        cursor: SystemMouseCursors.click,
        onEnter: (e) {
          setState(() => _hover = true);
          widget.onHoverChange?.call(true, e.position.dx);
        },
        onExit: (e) {
          setState(() => _hover = false);
          widget.onHoverChange?.call(false, e.position.dx);
        },
        child: Tooltip(
          waitDuration: Duration.zero,
          message: widget.spec.name,
          child: GestureDetector(
            onTap: widget.onTap,
            onSecondaryTapDown: widget.onSecondaryTapDown,
            child: AnimatedContainer(
              duration: fast,
              width: slotSize,
              height: slotSize,
              decoration: BoxDecoration(
                color: widget.isFocused
                    ? c.accentTint
                    : (_hover ? c.barHoverOverlay : UiColors.transparent),
                borderRadius: BorderRadius.circular(tokens.sm),
              ),
              child: Stack(
                alignment: Alignment.center,
                children: [
                  AnimatedScale(
                    scale: _hover ? 1.08 : 1.0,
                    duration: fast,
                    curve: tokens.ease,
                    child:
                        CreativeStudioFolderCatalog.isCreativeStudioGroup(
                          widget.spec.id,
                        )
                        ? const IcAppFolderBadge(size: 28)
                        : IcAppIcon(
                            appId: widget.spec.id,
                            icon: widget.spec.icon,
                            accentHex: widget.spec.accentHex,
                            size: iconSize,
                          ),
                  ),
                  if (widget.isWorking)
                    Positioned(
                      right: 3,
                      top: 3,
                      child: Container(
                        width: 7,
                        height: 7,
                        decoration: BoxDecoration(
                          color: c.working,
                          shape: BoxShape.circle,
                        ),
                      ),
                    ),
                  if (widget.isOpen)
                    Positioned(
                      bottom: 2,
                      child: AnimatedContainer(
                        duration: fast,
                        width: widget.isFocused ? 12 : 6,
                        height: widget.isFocused ? 3 : 2.5,
                        decoration: BoxDecoration(
                          color: widget.isFocused ? c.accent : c.textStrong,
                          borderRadius: BorderRadius.circular(1.5),
                        ),
                      ),
                    ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }
}
