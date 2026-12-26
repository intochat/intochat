import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import '../design/ic_icon.dart';
import '../design/ic_theme.dart';

final class IcToggle extends StatelessWidget {
  const IcToggle({
    super.key,
    required this.label,
    required this.value,
    required this.onChanged,
    this.help,
    this.enabled = true,
    this.semanticsId,
  });

  final String label;
  final bool value;
  final ValueChanged<bool>? onChanged;
  final String? help;
  final bool enabled;
  final String? semanticsId;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final active = enabled && onChanged != null;
    return Semantics(
      identifier: semanticsId,
      toggled: value,
      enabled: active,
      label: label,
      child: NakedButton(
        enabled: active,
        onPressed: active ? () => onChanged!(!value) : null,
        builder: (context, state, _) => Padding(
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
              AnimatedContainer(
                duration: t.motion.micro,
                curve: t.motion.easeOut,
                width: 38,
                height: 22,
                padding: const EdgeInsets.all(2),
                decoration: BoxDecoration(
                  color: value ? t.colors.accent : t.colors.borderStrong,
                  borderRadius: BorderRadius.circular(t.radii.pill),
                ),
                child: AnimatedAlign(
                  duration: t.motion.micro,
                  curve: t.motion.easeOut,
                  alignment: value
                      ? Alignment.centerRight
                      : Alignment.centerLeft,
                  child: Container(
                    width: 18,
                    height: 18,
                    decoration: BoxDecoration(
                      color: t.colors.surface,
                      shape: BoxShape.circle,
                    ),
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

final class IcCheckBox extends StatelessWidget {
  const IcCheckBox({
    super.key,
    required this.label,
    required this.value,
    required this.onChanged,
    this.enabled = true,
    this.semanticsId,
  });

  final String label;
  final bool value;
  final ValueChanged<bool>? onChanged;
  final bool enabled;
  final String? semanticsId;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final active = enabled && onChanged != null;
    return Semantics(
      identifier: semanticsId,
      checked: value,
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
              duration: t.motion.micro,
              width: 18,
              height: 18,
              alignment: Alignment.center,
              decoration: BoxDecoration(
                color: value ? t.colors.accent : t.colors.surface,
                borderRadius: BorderRadius.circular(5),
                border: Border.all(
                  color: value ? t.colors.accent : t.colors.borderStrong,
                ),
              ),
              child: value
                  ? IcIcon(name: 'check', size: 12, color: t.colors.onAccent)
                  : null,
            ),
            Flexible(child: Text(label, style: t.type.controlLabel)),
          ],
        ),
      ),
    );
  }
}
