import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/models/ui_models.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/layout/ic_panel.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';

final class IcMediaGrid extends StatelessWidget {
  const IcMediaGrid({
    super.key,
    required this.items,
    this.columns = 3,
    this.onSelect,
  });

  final List<MediaGridItemUiModel> items;
  final int columns;
  final ValueChanged<MediaGridItemUiModel>? onSelect;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return IcGrid(
      columns: columns,
      gap: t.space.p10,
      children: [
        for (final item in items)
          NakedButton(
            onPressed: onSelect != null ? () => onSelect!(item) : null,
            builder: (_, _, _) => Container(
              padding: EdgeInsets.all(t.space.p10),
              decoration: BoxDecoration(
                color: t.colors.surface,
                borderRadius: BorderRadius.circular(t.radii.card),
                border: Border.all(color: t.colors.border),
              ),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.start,
                spacing: t.space.p6,
                children: [
                  Container(
                    height: 76,
                    alignment: Alignment.center,
                    decoration: BoxDecoration(
                      color: t.colors.recessed,
                      borderRadius: BorderRadius.circular(t.radii.button),
                    ),
                    child: item.thumbnailUri.startsWith('assets/')
                        ? Image.asset(
                            item.thumbnailUri,
                            fit: BoxFit.cover,
                            errorBuilder: (_, _, _) =>
                                const IcIcon(name: 'image', size: 22),
                          )
                        : const IcIcon(name: 'image', size: 22),
                  ),
                  Text(
                    item.title,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.controlLabel,
                  ),
                  if (item.subtitle != null && item.subtitle!.isNotEmpty)
                    Text(
                      item.subtitle!,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: t.type.caption,
                    ),
                ],
              ),
            ),
          ),
      ],
    );
  }
}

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
        borderRadius: BorderRadius.circular(999),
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

final class IcGraphCanvas extends StatelessWidget {
  const IcGraphCanvas({
    super.key,
    required this.queryText,
    required this.nodes,
    required this.edges,
  });

  final String queryText;
  final List<GraphNodeItemUiModel> nodes;
  final List<GraphEdgeItemUiModel> edges;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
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
          Text(queryText, style: t.type.codeSmall),
          Wrap(
            spacing: t.space.p8,
            runSpacing: t.space.p8,
            children: [
              for (final n in nodes)
                IcBadge(
                  label: n.label,
                  icon: 'brain',
                  tone: n.tone == 'accent'
                      ? IcStatusTone.accent
                      : IcStatusTone.neutral,
                ),
            ],
          ),
          if (edges.isNotEmpty)
            Text(
              '${nodes.length} nodes · ${edges.length} edges',
              style: t.type.caption,
            ),
        ],
      ),
    );
  }
}
