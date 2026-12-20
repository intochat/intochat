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

