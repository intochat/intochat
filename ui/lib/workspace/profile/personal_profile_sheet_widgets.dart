part of 'personal_profile_sheet.dart';

class _TabPill extends StatelessWidget {
  const _TabPill({
    this.tabKey,
    required this.icon,
    required this.label,
    required this.selected,
    required this.onTap,
  });

  final Key? tabKey;
  final IconData icon;
  final String label;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final t = UiTokens.of(context);
    return InkWell(
      key: tabKey,
      onTap: onTap,
      borderRadius: BorderRadius.circular(t.button),
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
        decoration: BoxDecoration(
          color: selected ? c.accentTint : Colors.transparent,
          borderRadius: BorderRadius.circular(t.button),
          border: Border.all(
            color: selected
                ? c.accent.withValues(alpha: 0.4)
                : Colors.transparent,
          ),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(icon, size: 13, color: selected ? c.accent : c.textMuted),
            const SizedBox(width: 6),
            Text(
              label,
              style: UiType.textStyle(
                12,
                weight: selected ? FontWeight.w600 : FontWeight.w500,
                color: selected ? c.accent : c.textBody,
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _LabeledInput extends StatelessWidget {
  const _LabeledInput({
    this.fieldKey,
    required this.label,
    required this.controller,
    this.hint,
    this.prefixText,
    this.maxLines = 1,
    this.onChanged,
  });

  final Key? fieldKey;
  final String label;
  final TextEditingController controller;
  final String? hint;
  final String? prefixText;
  final int maxLines;
  final ValueChanged<String>? onChanged;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final t = UiTokens.of(context);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      mainAxisSize: MainAxisSize.min,
      children: [
        Text(
          label,
          style: UiType.textStyle(
            12,
            weight: FontWeight.w500,
            color: c.textMuted,
          ),
        ),
        const SizedBox(height: 5),
        TextField(
          key: fieldKey,
          controller: controller,
          maxLines: maxLines,
          onChanged: onChanged,
          style: UiType.textStyle(13, color: c.textStrong),
          decoration: InputDecoration(
            isDense: true,
            hintText: hint,
            prefixText: prefixText,
            hintStyle: UiType.textStyle(13, color: c.textSubtle),
            contentPadding: const EdgeInsets.symmetric(
              horizontal: 10,
              vertical: 9,
            ),
            filled: true,
            fillColor: c.surfaceSunk,
            border: OutlineInputBorder(
              borderRadius: BorderRadius.circular(t.sm),
              borderSide: BorderSide(color: c.borderInput),
            ),
          ),
        ),
      ],
    );
  }
}

class _InfoFactRow extends StatelessWidget {
  const _InfoFactRow({required this.label, required this.value});

  final String label;
  final String value;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 9),
      child: Row(
        children: [
          SizedBox(
            width: 140,
            child: Text(
              label,
              style: UiType.textStyle(12.5, color: c.textMuted),
            ),
          ),
          Expanded(
            child: SelectableText(
              value,
              style: UiType.textStyle(
                12.5,
                weight: FontWeight.w500,
                color: c.textStrong,
              ),
            ),
          ),
        ],
      ),
    );
  }
}
