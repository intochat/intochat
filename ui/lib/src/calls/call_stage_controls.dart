part of 'call_stage_view.dart';

class _TopActionPill extends StatelessWidget {
  const _TopActionPill({
    super.key,
    required this.icon,
    this.label,
    this.tooltip,
    this.accent,
    this.onTap,
  });

  final IconData icon;
  final String? label;
  final String? tooltip;
  final Color? accent;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final pill = InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(UiRadius.sm),
      child: Container(
        padding: EdgeInsets.symmetric(
          horizontal: label != null ? 10 : 8,
          vertical: 6,
        ),
        decoration: BoxDecoration(
          color: c.surfaceSunk,
          borderRadius: BorderRadius.circular(UiRadius.sm),
          border: Border.all(color: accent ?? c.borderHairline),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(icon, size: 14, color: accent ?? c.textStrong),
            if (label != null) ...[
              const SizedBox(width: 6),
              Text(
                label!,
                maxLines: 1,
                softWrap: false,
                style: UiType.textStyle(
                  12,
                  color: accent ?? c.textStrong,
                  weight: FontWeight.w500,
                ),
              ),
            ],
          ],
        ),
      ),
    );
    return tooltip != null ? Tooltip(message: tooltip!, child: pill) : pill;
  }
}

/// 44×44px Apple-minimalist circular control button for the voice stage dock.
class _CircularStageControl extends StatelessWidget {
  const _CircularStageControl({
    super.key,
    required this.icon,
    required this.active,
    this.tooltip,
    this.onTap,
    this.alertWhenInactive = true,
    this.danger = false,
  });

  final IconData icon;
  final bool active;
  final String? tooltip;
  final VoidCallback? onTap;
  final bool alertWhenInactive;
  final bool danger;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final showAlert = !danger && !active && alertWhenInactive;
    final bg = danger
        ? c.error
        : (showAlert
              ? c.errorBg
              : (active && !alertWhenInactive
                    ? _kVoiceStagePrimary
                    : _kVoiceStageSurface));
    final border = danger
        ? c.error
        : (showAlert
              ? c.error.withValues(alpha: 0.55)
              : (active && !alertWhenInactive
                    ? _kVoiceStagePrimaryOnDark
                    : Colors.white.withValues(alpha: 0.14)));
    final fg = danger
        ? Colors.white
        : (showAlert ? c.error : Colors.white);

    final circle = SizedBox(
      width: 44,
      height: 44,
      child: Material(
        color: bg,
        shape: CircleBorder(side: BorderSide(color: border)),
        clipBehavior: Clip.antiAlias,
        child: InkWell(
          onTap: onTap,
          customBorder: const CircleBorder(),
          child: Center(child: Icon(icon, size: 18, color: fg)),
        ),
      ),
    );
    return tooltip != null ? Tooltip(message: tooltip!, child: circle) : circle;
  }
}

/// 44×44px circular primary toggle paired with a compact device-picker chevron.
class _SplitDeviceControl extends StatelessWidget {
  const _SplitDeviceControl({
    super.key,
    required this.icon,
    required this.label,
    required this.active,
    required this.menuOpen,
    required this.onToggle,
    required this.onOpenMenu,
    required this.menuTooltip,
    this.alertWhenInactive = true,
  });

  final IconData icon;
  final String label;
  final bool active;
  final bool menuOpen;
  final VoidCallback? onToggle;
  final VoidCallback onOpenMenu;
  final String menuTooltip;
  final bool alertWhenInactive;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final showAlert = !active && alertWhenInactive;
    final fg = showAlert ? c.error : Colors.white;

    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        _CircularStageControl(
          icon: icon,
          tooltip: label,
          active: active,
          alertWhenInactive: alertWhenInactive,
          onTap: onToggle,
        ),
        const SizedBox(width: 2),
        Tooltip(
          message: menuTooltip,
          child: InkWell(
            onTap: onOpenMenu,
            borderRadius: BorderRadius.circular(999),
            child: Padding(
              padding: const EdgeInsets.symmetric(horizontal: 4, vertical: 10),
              child: Icon(
                menuOpen ? LucideIcons.chevronDown : LucideIcons.chevronUp,
                size: 13,
                color: menuOpen ? _kVoiceStagePrimaryOnDark : fg,
              ),
            ),
          ),
        ),
      ],
    );
  }
}
