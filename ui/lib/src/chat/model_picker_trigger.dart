part of 'model_picker.dart';

class _PickerChipTrigger extends StatefulWidget {
  const _PickerChipTrigger({
    required this.label,
    required this.isLocal,
    required this.isSpark,
    required this.open,
    required this.unavailable,
    required this.interactive,
    required this.maxWidth,
    required this.tooltip,
  });

  final String label;
  final bool isLocal;
  final bool isSpark;
  final bool open;
  final bool unavailable;
  final bool interactive;
  final double maxWidth;
  final String tooltip;

  @override
  State<_PickerChipTrigger> createState() => _PickerChipTriggerState();
}

class _PickerChipTriggerState extends State<_PickerChipTrigger> {
  bool _hovered = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final accent = _appleAccent(c);
    final unavailable = widget.unavailable;
    final bg = unavailable
        ? c.errorBg
        : (widget.open || _hovered ? _appleTile2(c) : _appleTile1(c));
    final borderColor = unavailable
        ? c.error.withValues(alpha: 0.45)
        : (widget.open ? accent : c.borderHairline);

    return Tooltip(
      message: widget.tooltip,
      child: MouseRegion(
        onEnter: widget.interactive
            ? (_) => setState(() => _hovered = true)
            : null,
        onExit: widget.interactive
            ? (_) => setState(() => _hovered = false)
            : null,
        child: ConstrainedBox(
          constraints: BoxConstraints(maxWidth: widget.maxWidth, minHeight: 30),
          child: AnimatedContainer(
            duration: tokens.fast,
            padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
            decoration: BoxDecoration(
              color: bg,
              borderRadius: BorderRadius.circular(999),
              border: Border.all(color: borderColor),
            ),
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                if (unavailable)
                  Icon(
                    LucideIcons.triangleAlert,
                    key: const ValueKey('model-pill-warning-icon'),
                    size: 13,
                    color: c.error,
                  )
                else if (widget.isLocal)
                  Container(
                    key: const ValueKey('model-pill-local-badge'),
                    padding: const EdgeInsets.symmetric(
                      horizontal: 5,
                      vertical: 1,
                    ),
                    decoration: BoxDecoration(
                      color: c.done.withValues(alpha: 0.16),
                      borderRadius: BorderRadius.circular(999),
                    ),
                    child: Text(
                      'Local',
                      style: UiType.textStyle(
                        11,
                        weight: FontWeight.w600,
                        color: c.done,
                        height: 1.2,
                      ),
                    ),
                  )
                else
                  Container(
                    key: const ValueKey('model-pill-status-dot'),
                    width: 7,
                    height: 7,
                    decoration: BoxDecoration(
                      shape: BoxShape.circle,
                      color: widget.isSpark ? accent : c.done,
                    ),
                  ),
                const SizedBox(width: 6),
                Flexible(
                  child: Text(
                    widget.label,
                    key: const ValueKey('model-pill-label'),
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      12.5,
                      weight: FontWeight.w500,
                      color: unavailable ? c.error : c.textStrong,
                      height: 1.2,
                    ),
                  ),
                ),
                if (widget.interactive) ...[
                  const SizedBox(width: 4),
                  Icon(
                    widget.open
                        ? LucideIcons.chevronUp
                        : LucideIcons.chevronDown,
                    size: 13,
                    color: unavailable ? c.error : c.textMuted,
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
