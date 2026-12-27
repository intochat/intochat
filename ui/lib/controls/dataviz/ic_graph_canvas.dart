import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/controls/models/ui_models.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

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
