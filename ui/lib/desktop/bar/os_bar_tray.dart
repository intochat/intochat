part of 'os_bar.dart';

class _PinVaultTrayChip extends StatelessWidget {
  const _PinVaultTrayChip({required this.snapshot});

  final PinVaultStatusSnapshot snapshot;

  @override
  Widget build(BuildContext context) {
    final total = snapshot.entries.length;
    final unlocked = snapshot.entries.where((e) => e.unlockedInRam).length;
    final IcStatusKind status;
    final String label;
    if (unlocked == total) {
      status = IcStatusKind.done;
      label = 'Unlocked in RAM ($unlocked/$total)';
    } else if (unlocked > 0) {
      status = IcStatusKind.working;
      label = 'Unlocked in RAM ($unlocked/$total)';
    } else {
      status = IcStatusKind.idle;
      label = 'Locked ($total)';
    }

    final tooltipLines = <String>[
      for (final entry in snapshot.entries)
        '${entry.name}: ${entry.unlockedInRam ? 'Unlocked in RAM' : 'Locked'} · ${switch (entry.receiverPresent) {
          true => 'receiver ready',
          false => 'no receiver',
          null => 'receiver unknown',
        }}',
    ];

    return Tooltip(
      message: tooltipLines.join('\n'),
      child: UiStatusChip(
        key: const ValueKey('os-bar-pin-vault-chip'),
        status: status,
        label: label,
        semanticsId: 'pin-vault-status',
      ),
    );
  }
}

class _StatusTray extends StatelessWidget {
  const _StatusTray({
    required this.notifications,
    this.presence,
    required this.tokensToday,
    this.computeSummary,
    this.showNotifications = true,
    this.showCompute = true,
    this.showClock = true,
    this.onOpenNotifications,
    this.onOpenCompute,
    this.onOpenClock,
    this.profileMenu,
  });

  final int notifications;
  final PresenceState? presence;
  final int tokensToday;
  final ComputeSummary? computeSummary;
  final bool showNotifications;
  final bool showCompute;
  final bool showClock;

  String _computePillLabel() {
    if (tokensToday >= 1000) {
      return '${(tokensToday / 1000).toStringAsFixed(1)}k';
    }
    if (tokensToday > 0) return '$tokensToday';
    final spent = computeSummary?.spentMicros ?? 0;
    if (spent > 0) {
      final dollars = spent / 1e6;
      return '\$${dollars.toStringAsFixed(4).replaceFirst(RegExp(r'\.?0+$'), '')}';
    }
    return '0';
  }

  final VoidCallback? onOpenNotifications;
  final VoidCallback? onOpenCompute;
  final VoidCallback? onOpenClock;
  final Widget? profileMenu;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final now = DateTime.now();
    final clock =
        '${now.hour.toString().padLeft(2, '0')}:${now.minute.toString().padLeft(2, '0')}';

    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        if (showCompute)
          _BarButton(
            key: const ValueKey('os-bar-compute'),
            tooltip: 'Compute & usage today',
            onTap: onOpenCompute ?? () {},
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                Icon(LucideIcons.zap, size: 16, color: c.accent),
                const SizedBox(width: 6),
                Text(
                  _computePillLabel(),
                  style: UiType.textStyle(
                    12.5,
                    weight: FontWeight.w600,
                    color: c.textBody,
                    tnum: true,
                  ),
                ),
              ],
            ),
          ),
        if (presence case final state?) ...[
          Tooltip(
            waitDuration: Duration.zero,
            message: 'Ino: ${state.name}',
            child: Container(
              key: const ValueKey('os-bar-presence-dot'),
              width: 8,
              height: 8,
              decoration: BoxDecoration(
                color: switch (state.name) {
                  'idle' => c.muted,
                  'working' || 'thinking' => c.accent,
                  'acting' || 'speaking' => c.done,
                  'needsYou' || 'attention' => c.accentHover,
                  'error' => c.error,
                  _ => c.muted,
                },
                shape: BoxShape.circle,
              ),
            ),
          ),
          const SizedBox(width: 4),
        ],
        if (showNotifications)
          _BarButton(
            key: const ValueKey('os-bar-notifications'),
            tooltip: 'Notifications',
            onTap: onOpenNotifications ?? () {},
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                Icon(LucideIcons.bell, size: 16, color: c.textBody),
                if (notifications > 0) ...[
                  const SizedBox(width: 5),
                  Container(
                    constraints: const BoxConstraints(minWidth: 16),
                    height: 16,
                    padding: const EdgeInsets.symmetric(horizontal: 4),
                    alignment: Alignment.center,
                    decoration: BoxDecoration(
                      color: c.accent,
                      borderRadius: BorderRadius.circular(tokens.pill),
                    ),
                    child: Text(
                      '$notifications',
                      style: UiType.textStyle(
                        12,
                        weight: FontWeight.w700,
                        color: c.onAccent,
                        tnum: true,
                      ),
                    ),
                  ),
                ],
              ],
            ),
          ),
        const SizedBox(width: 2),
        if (showClock)
          _BarButton(
            key: const ValueKey('os-bar-clock'),
            tooltip: 'Calendar & Schedule',
            onTap: onOpenClock ?? () {},
            child: Text(
              clock,
              style: UiType.textStyle(
                13,
                weight: FontWeight.w600,
                color: c.textStrong,
                tnum: true,
              ),
            ),
          ),
        if (profileMenu != null) ...[
          const SizedBox(width: 4),
          SizedBox(
            height: tokens.osBarBtnHeight,
            child: Center(child: profileMenu!),
          ),
        ],
      ],
    );
  }
}

class _BarButton extends StatefulWidget {
  const _BarButton({
    super.key,
    required this.child,
    required this.onTap,
    this.tooltip,
    this.selected = false,
  });

  final Widget child;
  final VoidCallback onTap;
  final String? tooltip;
  final bool selected;

  @override
  State<_BarButton> createState() => _BarButtonState();
}

class _BarButtonState extends State<_BarButton> {
  bool _hover = false;
  bool _focused = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final fast = UiMotion.effectiveDuration(context, tokens.fast);
    final button = FocusableActionDetector(
      mouseCursor: SystemMouseCursors.click,
      onShowFocusHighlight: (focused) => setState(() => _focused = focused),
      shortcuts: const {
        SingleActivator(LogicalKeyboardKey.enter): ActivateIntent(),
        SingleActivator(LogicalKeyboardKey.space): ActivateIntent(),
      },
      actions: {
        ActivateIntent: CallbackAction<ActivateIntent>(
          onInvoke: (_) {
            widget.onTap();
            return null;
          },
        ),
      },
      child: MouseRegion(
        cursor: SystemMouseCursors.click,
        onEnter: (_) => setState(() => _hover = true),
        onExit: (_) => setState(() => _hover = false),
        child: GestureDetector(
          behavior: HitTestBehavior.opaque,
          onTap: widget.onTap,
          child: AnimatedContainer(
            duration: fast,
            height: tokens.osBarBtnHeight,
            padding: const EdgeInsets.symmetric(horizontal: 10),
            decoration: BoxDecoration(
              color: widget.selected
                  ? c.accentTint
                  : (_hover ? c.barHoverOverlay : UiColors.transparent),
              borderRadius: BorderRadius.circular(tokens.sm),
              border: _focused ? Border.all(color: c.focus) : null,
            ),
            alignment: Alignment.center,
            child: widget.child,
          ),
        ),
      ),
    );
    final labeled = Semantics(
      button: true,
      excludeSemantics: true,
      label: widget.tooltip,
      child: button,
    );
    if (widget.tooltip == null) return labeled;
    return Tooltip(
      waitDuration: Duration.zero,
      message: widget.tooltip!,
      child: labeled,
    );
  }
}
