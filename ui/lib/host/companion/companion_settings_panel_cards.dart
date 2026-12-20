part of 'companion_settings_panel.dart';

class _MascotPickerCard extends StatelessWidget {
  const _MascotPickerCard({
    required this.persona,
    required this.selected,
    required this.matchFlavor,
    required this.duration,
    required this.onTap,
  });

  final MascotPersona persona;
  final bool selected;
  final bool matchFlavor;
  final Duration duration;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return GestureDetector(
      key: ValueKey('mascot-card-${persona.id.name}'),
      onTap: onTap,
      child: MouseRegion(
        cursor: SystemMouseCursors.click,
        child: AnimatedContainer(
          duration: duration,
          padding: const EdgeInsets.all(14),
          decoration: BoxDecoration(
            color: selected ? c.selectedOverlay : c.surface,
            borderRadius: BorderRadius.circular(tokens.card),
            border: Border.all(
              color: selected ? c.accent : c.borderHairline,
              width: selected ? 1.5 : 1,
            ),
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              LivingMascot(
                mascot: persona.id,
                matchPersonalityFlavor: matchFlavor,
                size: 56,
              ),
              const SizedBox(height: 10),
              Text(
                persona.displayName,
                style: UiType.textStyle(
                  14,
                  weight: FontWeight.w600,
                  color: c.textStrong,
                ),
              ),
              const SizedBox(height: 2),
              Text(
                persona.species,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                textAlign: TextAlign.center,
                style: UiType.textStyle(11.5, color: c.textMuted),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

class _ToggleRow extends StatelessWidget {
  const _ToggleRow({
    required this.title,
    required this.subtitle,
    required this.value,
    required this.onChanged,
    required this.switchKey,
  });

  final String title;
  final String subtitle;
  final bool value;
  final ValueChanged<bool> onChanged;
  final Key switchKey;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
      decoration: BoxDecoration(
        color: c.surface,
        borderRadius: BorderRadius.circular(tokens.card),
        border: Border.all(color: c.borderHairline),
      ),
      child: Row(
        children: [
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  title,
                  style: UiType.textStyle(
                    13.5,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
                const SizedBox(height: 2),
                Text(subtitle, style: UiType.textStyle(12, color: c.textMuted)),
              ],
            ),
          ),
          const SizedBox(width: 12),
          Switch.adaptive(key: switchKey, value: value, onChanged: onChanged),
        ],
      ),
    );
  }
}
