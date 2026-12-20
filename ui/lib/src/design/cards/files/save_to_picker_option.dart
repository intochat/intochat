part of 'save_to_picker.dart';

class _FolderOption extends StatefulWidget {
  const _FolderOption({
    required this.label,
    required this.selected,
    required this.onTap,
  });

  final String label;
  final bool selected;
  final VoidCallback onTap;

  @override
  State<_FolderOption> createState() => _FolderOptionState();
}

class _FolderOptionState extends State<_FolderOption> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Stop(
      onActivate: widget.onTap,
      builder: (context, v) {
        final lit = _hover || v.selected;
        return MouseRegion(
          cursor: SystemMouseCursors.click,
          onEnter: (_) => setState(() => _hover = true),
          onExit: (_) => setState(() => _hover = false),
          child: GestureDetector(
            onTap: widget.onTap,
            child: Container(
              padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 7),
              decoration: BoxDecoration(
                color: lit ? c.accent : UiColors.transparent,
                borderRadius: BorderRadius.circular(tokens.xs),
              ),
              child: Row(
                children: [
                  Expanded(
                    child: Text(
                      widget.label,
                      style: UiType.textStyle(
                        13,
                        weight: FontWeight.w500,
                        color: lit ? c.onAccent : c.textBody,
                      ),
                    ),
                  ),
                  if (widget.selected)
                    Icon(
                      LucideIcons.check,
                      size: 14,
                      color: lit ? c.onAccent : c.accent,
                    ),
                ],
              ),
            ),
          ),
        );
      },
    );
  }
}
