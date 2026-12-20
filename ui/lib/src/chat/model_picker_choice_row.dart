part of 'model_picker.dart';

class _ModelChoiceRow extends StatefulWidget {
  const _ModelChoiceRow({
    required this.choice,
    required this.active,
    this.onSelect,
    this.onPin,
    this.onUnlockKey,
  });

  final ModelChoice choice;
  final bool active;
  final ValueChanged<String>? onSelect;
  final ValueChanged<String>? onPin;
  final VoidCallback? onUnlockKey;

  @override
  State<_ModelChoiceRow> createState() => _ModelChoiceRowState();
}

class _ModelChoiceRowState extends State<_ModelChoiceRow> {
  bool _hovered = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final accent = _appleAccent(c);
    final choice = widget.choice;
    final note = choice.note?.trim();
    final hasNote = note != null && note.isNotEmpty;
    final isInstallable = !choice.available && isInstallableModelNote(note);
    final canUnlockKey =
        !choice.available &&
        !isInstallable &&
        widget.onUnlockKey != null &&
        (isApiKeyModelNote(note) || resolveKeyedProviderId(choice) != null);
    final canChoose =
        (choice.available || isInstallable) && widget.onSelect != null;
    final canInteract = canChoose || canUnlockKey;
    final canPin = (choice.available || isInstallable) && widget.onPin != null;
    final spec = BrandVisuals.fromNode(
      label: choice.label,
      iconKey: choice.icon,
    );
    final progress = choice.progress;

    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 1),
      child: MouseRegion(
        onEnter: canInteract ? (_) => setState(() => _hovered = true) : null,
        onExit: canInteract ? (_) => setState(() => _hovered = false) : null,
        child: Container(
          key: ValueKey('model-row:${choice.id}'),
          decoration: BoxDecoration(
            color: widget.active
                ? accent.withValues(alpha: 0.14)
                : (_hovered && canInteract
                      ? _appleTile2(c)
                      : Colors.transparent),
            borderRadius: BorderRadius.circular(UiTokens.of(context).sm),
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Row(
                crossAxisAlignment: CrossAxisAlignment.center,
                children: [
                  Expanded(
                    child: MouseRegion(
                      cursor: canInteract
                          ? SystemMouseCursors.click
                          : SystemMouseCursors.basic,
                      child: GestureDetector(
                        behavior: HitTestBehavior.opaque,
                        onTap: canChoose
                            ? () => widget.onSelect!(choice.id)
                            : (canUnlockKey ? widget.onUnlockKey : null),
                        child: Padding(
                          padding: const EdgeInsets.fromLTRB(8, 7, 6, 7),
                          child: Opacity(
                            opacity: choice.available ? 1.0 : 0.55,
                            child: Row(
                              crossAxisAlignment: CrossAxisAlignment.center,
                              children: [
                                IcBrandIcon(spec: spec, size: 15),
                                const SizedBox(width: 8),
                                Expanded(
                                  child: Column(
                                    mainAxisSize: MainAxisSize.min,
                                    crossAxisAlignment:
                                        CrossAxisAlignment.start,
                                    children: [
                                      Row(
                                        children: [
                                          Flexible(
                                            child: Text(
                                              choice.label,
                                              maxLines: 1,
                                              overflow: TextOverflow.ellipsis,
                                              style: UiType.textStyle(
                                                13,
                                                weight: widget.active
                                                    ? FontWeight.w600
                                                    : FontWeight.w500,
                                                color: c.textStrong,
                                              ),
                                            ),
                                          ),
                                          if (widget.active) ...[
                                            const SizedBox(width: 5),
                                            Icon(
                                              LucideIcons.check,
                                              size: 13,
                                              color: accent,
                                            ),
                                          ],
                                        ],
                                      ),
                                      if (hasNote) ...[
                                        const SizedBox(height: 1),
                                        Text(
                                          canUnlockKey
                                              ? '$note Â· Click to add â†’'
                                              : note,
                                          maxLines: 2,
                                          overflow: TextOverflow.ellipsis,
                                          style: UiType.textStyle(
                                            11.5,
                                            weight: canUnlockKey
                                                ? FontWeight.w600
                                                : FontWeight.w400,
                                            color: canUnlockKey
                                                ? accent
                                                : c.textMuted,
                                          ),
                                        ),
                                      ],
                                    ],
                                  ),
                                ),
                              ],
                            ),
                          ),
                        ),
                      ),
                    ),
                  ),
                  if (isInstallable && widget.onSelect != null)
                    Padding(
                      padding: const EdgeInsets.only(right: 4),
                      child: GestureDetector(
                        key: ValueKey('model-install:${choice.id}'),
                        behavior: HitTestBehavior.opaque,
                        onTap: () => widget.onSelect!(choice.id),
                        child: Container(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 7,
                            vertical: 4,
                          ),
                          decoration: BoxDecoration(
                            color: accent.withValues(alpha: 0.14),
                            borderRadius: BorderRadius.circular(
                              UiTokens.of(context).xs,
                            ),
                            border: Border.all(
                              color: accent.withValues(alpha: 0.35),
                            ),
                          ),
                          child: Row(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              Icon(
                                LucideIcons.download,
                                size: 11.5,
                                color: accent,
                              ),
                              const SizedBox(width: 4),
                              Text(
                                'Install',
                                style: UiType.textStyle(
                                  11.5,
                                  weight: FontWeight.w600,
                                  color: accent,
                                ),
                              ),
                            ],
                          ),
                        ),
                      ),
                    ),
                  if (widget.onPin != null)
                    Padding(
                      padding: const EdgeInsets.only(right: 6),
                      child: Tooltip(
                        message: 'Set ${choice.label} as default for new chats',
                        child: GestureDetector(
                          key: ValueKey('model-pin:${choice.id}'),
                          behavior: HitTestBehavior.opaque,
                          onTap: canPin ? () => widget.onPin!(choice.id) : null,
                          child: Container(
                            padding: const EdgeInsets.symmetric(
                              horizontal: 7,
                              vertical: 4,
                            ),
                            decoration: BoxDecoration(
                              color: _hovered && canPin
                                  ? _appleTile1(c)
                                  : _appleTile2(c),
                              borderRadius: BorderRadius.circular(
                                UiTokens.of(context).xs,
                              ),
                              border: Border.all(color: c.borderHairline),
                            ),
                            child: Text(
                              'Default',
                              style: UiType.textStyle(
                                11,
                                weight: FontWeight.w500,
                                color: canPin ? c.textMuted : c.textSubtle,
                              ),
                            ),
                          ),
                        ),
                      ),
                    ),
                ],
              ),
              if (progress != null)
                Padding(
                  padding: const EdgeInsets.fromLTRB(8, 0, 8, 5),
                  child: ClipRRect(
                    borderRadius: BorderRadius.circular(999),
                    child: LinearProgressIndicator(
                      value: progress.isNaN ? null : progress.clamp(0.0, 1.0),
                      minHeight: 3,
                      color: accent,
                      backgroundColor: _appleTile2(c),
                    ),
                  ),
                ),
            ],
          ),
        ),
      ),
    );
  }
}

