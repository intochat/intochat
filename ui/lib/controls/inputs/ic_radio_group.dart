import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/inputs/ic_select.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcRadioGroup extends StatelessWidget {
  const IcRadioGroup({
    super.key,
    this.label,
    this.selectedId,
    required this.options,
    this.horizontal = false,
    this.onChanged,
  });

  final String? label;
  final String? selectedId;
  final List<IcSelectOption> options;
  final bool horizontal;
  final ValueChanged<String>? onChanged;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final items = [
      for (final opt in options)
        NakedButton(
          onPressed: onChanged != null ? () => onChanged!(opt.id) : null,
          builder: (_, state, _) {
            final sel = opt.id == selectedId;
            return Row(
              mainAxisSize: MainAxisSize.min,
              spacing: t.space.p8,
              children: [
                AnimatedContainer(
                  duration: t.motion.control,
                  width: 16,
                  height: 16,
                  decoration: BoxDecoration(
                    color: t.colors.surface,
                    shape: BoxShape.circle,
                    border: Border.all(
                      color: sel
                          ? t.colors.accent
                          : state.isHovered
                          ? t.colors.inkMuted
                          : t.colors.borderStrong,
                      width: sel ? 4.5 : 1.5,
                    ),
                    boxShadow: state.isFocused ? t.focusRing : const [],
                  ),
                ),
                Text(opt.label, style: t.type.controlLabel),
              ],
            );
          },
        ),
    ];

    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.start,
      spacing: t.space.p8,
      children: [
        if (label != null && label!.isNotEmpty)
          Text(label!, style: t.type.caption.copyWith(color: t.colors.ink)),
        horizontal
            ? Wrap(
                spacing: t.space.p14,
                runSpacing: t.space.p8,
                children: items,
              )
            : Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.start,
                spacing: t.space.p8,
                children: items,
              ),
      ],
    );
  }
}
