part of 'compact_places.dart';

final class _Page extends StatelessWidget {
  const _Page({
    required this.title,
    required this.subtitle,
    required this.child,
  });

  final String title;
  final String subtitle;
  final Widget child;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return ColoredBox(
      color: c.surfacePage,
      child: SingleChildScrollView(
        padding: const EdgeInsets.fromLTRB(16, 18, 16, 24),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text(
              title,
              style: UiType.displayStyle(
                30,
                weight: FontWeight.w800,
                color: c.textStrong,
              ),
            ),
            const SizedBox(height: 2),
            Text(subtitle, style: UiType.textStyle(12, color: c.textMuted)),
            const SizedBox(height: 16),
            child,
          ],
        ),
      ),
    );
  }
}

final class _Row extends StatelessWidget {
  const _Row({
    required this.icon,
    required this.title,
    required this.detail,
    required this.onTap,
  });

  final IconData icon;
  final String title;
  final String detail;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.only(bottom: 8),
      child: InkWell(
        onTap: onTap,
        borderRadius: BorderRadius.circular(12),
        child: Container(
          padding: const EdgeInsets.all(12),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(12),
            border: Border.all(color: c.borderHairline),
          ),
          child: Row(
            children: [
              Icon(icon, size: 17, color: c.accent),
              const SizedBox(width: 10),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      title,
                      style: UiType.textStyle(
                        13,
                        weight: FontWeight.w700,
                        color: c.textStrong,
                      ),
                    ),
                    Text(
                      detail,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(11.5, color: c.textMuted),
                    ),
                  ],
                ),
              ),
              Icon(LucideIcons.chevronRight, size: 15, color: c.textMuted),
            ],
          ),
        ),
      ),
    );
  }
}

final class _Empty extends StatelessWidget {
  const _Empty({
    required this.icon,
    required this.title,
    required this.detail,
    required this.action,
    required this.onPressed,
  });

  final IconData icon;
  final String title;
  final String detail;
  final String action;
  final VoidCallback onPressed;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      padding: const EdgeInsets.all(20),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(14),
        border: Border.all(color: c.borderHairline),
      ),
      child: Column(
        children: [
          Icon(icon, size: 28, color: c.textMuted),
          const SizedBox(height: 10),
          Text(
            title,
            style: UiType.textStyle(
              14,
              weight: FontWeight.w700,
              color: c.textStrong,
            ),
          ),
          const SizedBox(height: 4),
          Text(
            detail,
            textAlign: TextAlign.center,
            style: UiType.textStyle(12, color: c.textMuted),
          ),
          const SizedBox(height: 12),
          UiMixButton.preset(
            label: action,
            style: UiMixButtonStyle.secondary,
            compact: true,
            onPressed: onPressed,
          ),
        ],
      ),
    );
  }
}
