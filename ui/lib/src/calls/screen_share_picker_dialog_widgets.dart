part of 'screen_share_picker_dialog.dart';

class _TabChip extends StatelessWidget {
  const _TabChip({
    required this.label,
    required this.icon,
    required this.selected,
    required this.onTap,
  });

  final String label;
  final IconData icon;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return InkWell(
      borderRadius: BorderRadius.circular(UiRadius.sm),
      onTap: onTap,
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 7),
        decoration: BoxDecoration(
          color: selected ? c.accentTint : c.surfaceSunk,
          borderRadius: BorderRadius.circular(UiRadius.sm),
          border: Border.all(color: selected ? c.accent : c.borderHairline),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(icon, size: 14, color: selected ? c.accent : c.textMuted),
            const SizedBox(width: 6),
            Text(
              label,
              style: UiType.tabularStyle(
                12.5,
                color: selected ? c.accent : c.textStrong,
                weight: FontWeight.w600,
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _TogglePill extends StatelessWidget {
  const _TogglePill({
    required this.icon,
    required this.label,
    required this.value,
    required this.onChanged,
  });

  final IconData icon;
  final String label;
  final bool value;
  final ValueChanged<bool> onChanged;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return InkWell(
      borderRadius: BorderRadius.circular(UiRadius.sm),
      onTap: () => onChanged(!value),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          UiMixCheckbox(value: value, onChanged: onChanged),
          const SizedBox(width: 6),
          Icon(icon, size: 14, color: value ? c.accent : c.textMuted),
          const SizedBox(width: 6),
          Text(
            label,
            style: UiType.textStyle(
              12.5,
              color: c.textStrong,
              weight: FontWeight.w500,
            ),
          ),
        ],
      ),
    );
  }
}
