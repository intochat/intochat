import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/controls/models/ui_models.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcTaskProgressCard extends StatefulWidget {
  const IcTaskProgressCard({
    super.key,
    required this.title,
    required this.steps,
    this.collapsible = true,
  });

  final String title;
  final List<TaskProgressStepUiModel> steps;
  final bool collapsible;

  @override
  State<IcTaskProgressCard> createState() => _IcTaskProgressCardState();
}

final class _IcTaskProgressCardState extends State<IcTaskProgressCard> {
  bool _open = true;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final doneCount = widget.steps
        .where((s) => s.status.toLowerCase() == 'done')
        .length;
    return Container(
      padding: EdgeInsets.all(t.space.p12),
      decoration: BoxDecoration(
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p8,
        children: [
          NakedButton(
            onPressed: widget.collapsible
                ? () => setState(() => _open = !_open)
                : null,
            builder: (_, _, _) => Row(
              spacing: t.space.p8,
              children: [
                IcIcon(name: 'sparkles', size: 15, color: t.colors.accent),
                Expanded(child: Text(widget.title, style: t.type.controlLabel)),
                IcBadge(
                  label: '$doneCount/${widget.steps.length}',
                  tone: doneCount == widget.steps.length
                      ? IcStatusTone.done
                      : IcStatusTone.thinking,
                ),
                if (widget.collapsible)
                  IcIcon(
                    name: _open ? 'chevron-down' : 'chevron-right',
                    size: 14,
                  ),
              ],
            ),
          ),
          if (_open)
            for (final step in widget.steps)
              Row(
                spacing: t.space.p8,
                children: [
                  IcIcon(
                    name: switch (step.status.toLowerCase()) {
                      'done' => 'circle-check-big',
                      'working' => 'loader-circle',
                      'error' => 'triangle-alert',
                      _ => 'clock',
                    },
                    size: 13,
                    color: switch (step.status.toLowerCase()) {
                      'done' => t.colors.done,
                      'working' => t.colors.accent,
                      'error' => t.colors.fault,
                      _ => t.colors.inkMuted,
                    },
                  ),
                  Expanded(child: Text(step.label, style: t.type.caption)),
                ],
              ),
        ],
      ),
    );
  }
}
