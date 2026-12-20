part of 'screen_collab_overlay.dart';

class _InoApprovalCard extends StatelessWidget {
  const _InoApprovalCard({
    required this.label,
    required this.onApprove,
    required this.onCancel,
  });

  final String label;
  final VoidCallback onApprove;
  final VoidCallback onCancel;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Material(
      color: UiColors.transparent,
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Container(
            width: 36,
            height: 36,
            decoration: BoxDecoration(
              shape: BoxShape.circle,
              border: Border.all(color: c.accent, width: 3),
              color: c.accent.withValues(alpha: 0.25),
            ),
            child: Icon(LucideIcons.sparkles, size: 16, color: c.accent),
          ),
          const SizedBox(width: 8),
          Container(
            padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
            decoration: BoxDecoration(
              color: c.surfaceCard,
              borderRadius: BorderRadius.circular(tokens.button),
              border: Border.all(color: c.accent, width: 1.5),
              boxShadow: UiShadows.lg(c),
            ),
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                ConstrainedBox(
                  constraints: const BoxConstraints(maxWidth: 160),
                  child: Text(
                    label,
                    maxLines: 2,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      12,
                      color: c.textStrong,
                      weight: FontWeight.w600,
                    ),
                  ),
                ),
                const SizedBox(width: 8),
                UiMixButton.preset(
                  label: 'Cancel',
                  style: UiMixButtonStyle.secondary,
                  compact: true,
                  onPressed: onCancel,
                ),
                const SizedBox(width: 4),
                UiMixButton.preset(
                  label: 'Allow',
                  style: UiMixButtonStyle.primary,
                  compact: true,
                  onPressed: onApprove,
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }
}

class _RemoteCursorBadge extends StatelessWidget {
  const _RemoteCursorBadge({required this.name, required this.color});

  final String name;
  final Color color;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        Icon(LucideIcons.mousePointer2, size: 16, color: color),
        const SizedBox(width: 2),
        Container(
          padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 2),
          decoration: BoxDecoration(
            color: color,
            borderRadius: BorderRadius.circular(UiRadius.xs),
          ),
          child: Text(
            name,
            style: UiType.textStyle(
              11.5,
              color: c.onAccent,
              weight: FontWeight.w600,
            ),
          ),
        ),
      ],
    );
  }
}

class _LaserPing extends StatelessWidget {
  const _LaserPing({required this.createdAt, required this.color});

  final DateTime createdAt;
  final Color color;

  @override
  Widget build(BuildContext context) {
    final ageMs = DateTime.now().difference(createdAt).inMilliseconds;
    final t = (ageMs / 2200.0).clamp(0.0, 1.0);
    final opacity = (1.0 - t).clamp(0.0, 1.0);
    return Opacity(
      opacity: opacity,
      child: Container(
        width: 36,
        height: 36,
        decoration: BoxDecoration(
          shape: BoxShape.circle,
          border: Border.all(color: color, width: 2.5),
          color: color.withValues(alpha: 0.22),
        ),
      ),
    );
  }
}

class _Badge extends StatelessWidget {
  const _Badge({required this.icon, required this.label, required this.color});

  final IconData icon;
  final String label;
  final Color color;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
      decoration: BoxDecoration(
        color: color.withValues(alpha: 0.14),
        borderRadius: BorderRadius.circular(UiRadius.xs),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(icon, size: 12, color: color),
          const SizedBox(width: 4),
          Text(
            label,
            style: UiType.textStyle(
              11.5,
              color: color,
              weight: FontWeight.w600,
            ),
          ),
        ],
      ),
    );
  }
}

class _ToolbarButton extends StatelessWidget {
  const _ToolbarButton({
    required this.icon,
    required this.label,
    required this.onTap,
    this.active = false,
    this.danger = false,
  });

  final IconData icon;
  final String label;
  final VoidCallback onTap;
  final bool active;
  final bool danger;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final fg = danger ? c.error : (active ? c.accent : c.textStrong);
    final bg = danger ? c.errorBg : (active ? c.accentTint : c.surfaceSunk);
    return InkWell(
      borderRadius: BorderRadius.circular(UiRadius.sm),
      onTap: onTap,
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
        decoration: BoxDecoration(
          color: bg,
          borderRadius: BorderRadius.circular(UiRadius.sm),
          border: Border.all(
            color: danger ? c.error : (active ? c.accent : c.borderHairline),
          ),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(icon, size: 13.5, color: fg),
            const SizedBox(width: 6),
            Text(
              label,
              style: UiType.textStyle(12, color: fg, weight: FontWeight.w600),
            ),
          ],
        ),
      ),
    );
  }
}
