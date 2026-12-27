import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcToggle extends StatelessWidget {
  const IcToggle({
    super.key,
    required this.label,
    required this.value,
    required this.onChanged,
    this.help,
    this.enabled = true,
    this.showLabel = true,
    this.semanticsId,
  });

  final String label;
  final bool value;
  final ValueChanged<bool>? onChanged;
  final String? help;
  final bool enabled;
  final bool showLabel;
  final String? semanticsId;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final active = enabled && onChanged != null;
    final pill = AnimatedContainer(
      duration: t.motion.control,
      curve: t.motion.easeOut,
      width: 36,
      height: 20,
      padding: const EdgeInsets.all(2),
      decoration: BoxDecoration(
        color: value ? t.colors.accent : t.colors.borderStrong,
        borderRadius: BorderRadius.circular(t.radii.pill),
      ),
      child: AnimatedAlign(
        duration: t.motion.control,
        curve: t.motion.easeOut,
        alignment: value ? Alignment.centerRight : Alignment.centerLeft,
        child: Container(
          width: 16,
          height: 16,
          decoration: BoxDecoration(
            color: t.colors.contrastWell,
            shape: BoxShape.circle,
          ),
        ),
      ),
    );

    return Semantics(
      identifier: semanticsId,
      toggled: value,
      enabled: active,
      label: label,
      child: NakedButton(
        enabled: active,
        onPressed: active ? () => onChanged!(!value) : null,
        builder: (context, state, _) {
          final focusedPill = DecoratedBox(
            decoration: BoxDecoration(
              borderRadius: BorderRadius.circular(t.radii.pill),
              boxShadow: state.isFocused ? t.focusRing : const [],
            ),
            child: pill,
          );
          return LayoutBuilder(
            builder: (_, constraints) {
              final compact =
                  !showLabel || label.isEmpty || !constraints.maxWidth.isFinite;
              if (compact) {
                return Padding(
                  padding: EdgeInsets.symmetric(vertical: t.space.p4),
                  child: focusedPill,
                );
              }
              return Padding(
                padding: EdgeInsets.symmetric(vertical: t.space.p4),
                child: Row(
                  spacing: t.space.p12,
                  children: [
                    Expanded(
                      child: Column(
                        mainAxisSize: MainAxisSize.min,
                        crossAxisAlignment: CrossAxisAlignment.start,
                        spacing: 2,
                        children: [
                          Text(label, style: t.type.controlLabel),
                          if (help != null && help!.isNotEmpty)
                            Text(help!, style: t.type.caption),
                        ],
                      ),
                    ),
                    focusedPill,
                  ],
                ),
              );
            },
          );
        },
      ),
    );
  }
}
