import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/inputs/ic_select.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcSegmentedControl extends StatelessWidget {
  const IcSegmentedControl({
    super.key,
    this.selectedId,
    required this.options,
    this.onChanged,
  });

  final String? selectedId;
  final List<IcSelectOption> options;
  final ValueChanged<String>? onChanged;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: const EdgeInsets.all(2),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.md),
        border: Border.all(color: t.colors.border),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        spacing: 2,
        children: [
          for (final opt in options)
            Flexible(
              fit: FlexFit.loose,
              child: NakedButton(
                onPressed: onChanged != null ? () => onChanged!(opt.id) : null,
                builder: (_, state, _) {
                  final sel = opt.id == selectedId;
                  return AnimatedContainer(
                    duration: t.motion.control,
                    padding: EdgeInsets.symmetric(
                      horizontal: t.space.p10,
                      vertical: t.space.p6,
                    ),
                    decoration: BoxDecoration(
                      color: sel
                          ? t.colors.surface
                          : state.isHovered
                          ? t.colors.overlayHover
                          : const Color(0x00000000),
                      borderRadius: BorderRadius.circular(t.radii.sm),
                      border: sel
                          ? Border.all(color: t.colors.borderStrong)
                          : null,
                      boxShadow: state.isFocused
                          ? t.focusRing
                          : sel
                          ? t.elevation.md
                          : const [],
                    ),
                    child: Text(
                      opt.label,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      softWrap: false,
                      style: sel
                          ? t.type.captionStrong.copyWith(
                              fontSize: 11,
                              color: t.colors.ink,
                            )
                          : t.type.caption.copyWith(
                              fontSize: 11,
                              color: t.colors.inkMuted,
                            ),
                    ),
                  );
                },
              ),
            ),
        ],
      ),
    );
  }
}
