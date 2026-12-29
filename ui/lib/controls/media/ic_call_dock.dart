import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/models/ui_models.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcCallDock extends StatelessWidget {
  const IcCallDock({super.key, required this.actions, this.onAction});

  final List<CallDockActionUiModel> actions;
  final ValueChanged<CallDockActionUiModel>? onAction;

  static IcButtonTone _toneOf(String raw) => switch (raw.toLowerCase()) {
    'danger' => IcButtonTone.dangerPrimary,
    'accent' => IcButtonTone.primary,
    _ => IcButtonTone.secondary,
  };

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return LayoutBuilder(
      builder: (_, constraints) {
        final narrow =
            constraints.maxWidth.isFinite && constraints.maxWidth < 420;
        return Center(
          child: Container(
            padding: EdgeInsets.symmetric(
              horizontal: t.space.p14,
              vertical: t.space.p8,
            ),
            decoration: BoxDecoration(
              color: t.colors.surface,
              borderRadius: BorderRadius.circular(
                narrow ? t.radii.cardV81 : t.radii.pill,
              ),
              border: Border.all(color: t.colors.borderStrong),
              boxShadow: t.elevation.md,
            ),
            child: Wrap(
              spacing: t.space.p8,
              runSpacing: t.space.p6,
              alignment: WrapAlignment.center,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                for (final a in actions)
                  if (a.label == null || a.label!.trim().isEmpty)
                    IcIconButton(
                      semanticsId: a.key,
                      icon: a.icon,
                      tooltip: a.tooltip,
                      tone: _toneOf(a.tone),
                      size: 38,
                      onPressed: onAction != null ? () => onAction!(a) : null,
                    )
                  else
                    IcButton(
                      semanticsId: a.key,
                      label: a.label!,
                      icon: a.icon,
                      tone: _toneOf(a.tone),
                      size: IcControlSize.md,
                      onPressed: onAction != null ? () => onAction!(a) : null,
                    ),
              ],
            ),
          ),
        );
      },
    );
  }
}
