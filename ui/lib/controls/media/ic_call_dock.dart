import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/models/ui_models.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcCallDock extends StatelessWidget {
  const IcCallDock({super.key, required this.actions, this.onAction});

  final List<CallDockActionUiModel> actions;
  final ValueChanged<CallDockActionUiModel>? onAction;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: EdgeInsets.symmetric(
        horizontal: t.space.p12,
        vertical: t.space.p8,
      ),
      decoration: BoxDecoration(
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.pill),
        border: Border.all(color: t.colors.borderStrong),
      ),
      child: Wrap(
        spacing: t.space.p8,
        runSpacing: t.space.p6,
        crossAxisAlignment: WrapCrossAlignment.center,
        children: [
          for (final a in actions)
            IcButton(
              semanticsId: a.key,
              label: a.label ?? a.tooltip,
              icon: a.icon,
              tone: switch (a.tone.toLowerCase()) {
                'danger' => IcButtonTone.dangerPrimary,
                'accent' => IcButtonTone.primary,
                _ => IcButtonTone.secondary,
              },
              onPressed: onAction != null ? () => onAction!(a) : null,
            ),
        ],
      ),
    );
  }
}
