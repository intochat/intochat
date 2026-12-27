import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcCheckBox extends StatelessWidget {
  const IcCheckBox({
    super.key,
    required this.label,
    required this.value,
    required this.onChanged,
    this.indeterminate = false,
    this.enabled = true,
    this.semanticsId,
  });

  final String label;
  final bool value;
  final ValueChanged<bool>? onChanged;
  final bool indeterminate;
  final bool enabled;
  final String? semanticsId;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final active = enabled && onChanged != null;
    final filled = value || indeterminate;
    return Semantics(
      identifier: semanticsId,
      checked: indeterminate ? null : value,
      mixed: indeterminate,
      enabled: active,
      label: label,
      child: NakedButton(
        enabled: active,
        onPressed: active ? () => onChanged!(!value) : null,
        builder: (context, state, _) => Row(
          mainAxisSize: MainAxisSize.min,
          spacing: t.space.p8,
          children: [
            AnimatedContainer(
              duration: t.motion.control,
              width: 16,
              height: 16,
              alignment: Alignment.center,
              decoration: BoxDecoration(
                color: filled
                    ? t.colors.accent
                    : state.isHovered
                    ? t.colors.overlayHover
                    : t.colors.surface,
                borderRadius: BorderRadius.circular(t.radii.bar),
                border: Border.all(
                  color: filled ? t.colors.accent : t.colors.borderStrong,
                  width: 1.5,
                ),
                boxShadow: state.isFocused ? t.focusRing : const [],
              ),
              child: indeterminate
                  ? IcIcon(
                      name: 'minus',
                      size: 11,
                      color: t.colors.contrastWell,
                    )
                  : value
                  ? IcIcon(
                      name: 'check',
                      size: 11,
                      color: t.colors.contrastWell,
                    )
                  : null,
            ),
            if (label.isNotEmpty)
              Flexible(child: Text(label, style: t.type.controlLabel)),
          ],
        ),
      ),
    );
  }
}
