import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/models/ui_models.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcBreadcrumbBar extends StatelessWidget {
  const IcBreadcrumbBar({super.key, required this.segments, this.onSelect});

  final List<BreadcrumbItemUiModel> segments;
  final ValueChanged<String>? onSelect;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Wrap(
      spacing: t.space.p4,
      runSpacing: t.space.p4,
      crossAxisAlignment: WrapCrossAlignment.center,
      children: [
        for (var i = 0; i < segments.length; i++) ...[
          if (i > 0)
            IcIcon(name: 'caret-right', size: 12, color: t.colors.inkMuted),
          NakedButton(
            onPressed: onSelect != null
                ? () => onSelect!(segments[i].id)
                : null,
            builder: (_, state, _) {
              final isLast = i == segments.length - 1;
              return Container(
                padding: const EdgeInsets.symmetric(horizontal: 4, vertical: 2),
                decoration: BoxDecoration(
                  color: state.isHovered
                      ? t.colors.overlayHover
                      : const Color(0x00000000),
                  borderRadius: BorderRadius.circular(t.radii.bar),
                  boxShadow: state.isFocused ? t.focusRing : const [],
                ),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  spacing: 4,
                  children: [
                    if (segments[i].icon != null &&
                        segments[i].icon!.isNotEmpty)
                      IcIcon(
                        name: segments[i].icon!,
                        size: 13,
                        color: isLast ? t.colors.ink : t.colors.inkMuted,
                      ),
                    Text(
                      segments[i].label,
                      style: isLast
                          ? t.type.bodyStrong.copyWith(
                              fontSize: 12,
                              color: t.colors.ink,
                            )
                          : t.type.caption.copyWith(
                              color: state.isHovered
                                  ? t.colors.ink
                                  : t.colors.inkMuted,
                            ),
                    ),
                  ],
                ),
              );
            },
          ),
        ],
      ],
    );
  }
}
