part of 'chat_sidebar.dart';

class _FavouriteTile extends StatelessWidget {
  const _FavouriteTile({
    required this.thread,
    required this.selected,
    required this.onTap,
  });

  final ChatShelfThreadDto thread;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(UiRadius.sm),
      child: Container(
        padding: const EdgeInsets.symmetric(vertical: 6, horizontal: 4),
        decoration: BoxDecoration(
          color: selected ? c.surfaceCard : UiColors.transparent,
          borderRadius: BorderRadius.circular(UiRadius.sm),
          border: Border.all(
            color: selected ? c.borderHairline : UiColors.transparent,
          ),
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            if (thread.isMain)
              const UiInoTile(size: 28)
            else
              UiAvatar(
                name: thread.title,
                imageUrl: thread.avatarUrl,
                size: 28,
              ),
            const SizedBox(height: 4),
            Text(
              thread.title,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              textAlign: TextAlign.center,
              style: UiType.textStyle(
                11.5,
                weight: FontWeight.w500,
                color: selected ? c.textStrong : c.textMuted,
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _SidebarLinkAction extends StatelessWidget {
  const _SidebarLinkAction({
    super.key,
    required this.label,
    required this.onTap,
  });

  final String label;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(UiRadius.xs),
      child: Padding(
        padding: const EdgeInsets.symmetric(horizontal: 4, vertical: 2),
        child: Text(
          label,
          style: UiType.textStyle(
            12,
            weight: FontWeight.w500,
            color: c.textMuted,
          ),
        ),
      ),
    );
  }
}

class _MenuRow extends StatelessWidget {
  const _MenuRow({required this.icon, required this.label});

  final IconData icon;
  final String label;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        Icon(icon, size: 15, color: c.textMuted),
        const SizedBox(width: 10),
        Text(label, style: UiType.textStyle(13, color: c.textStrong)),
      ],
    );
  }
}
