part of 'brain_scene.dart';

class _DagNodeCard extends StatelessWidget {
  const _DagNodeCard({
    required this.node,
    required this.selected,
    required this.onTap,
  });

  final BrainGraphNode node;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final colors = theme.colorScheme;
    const initialKinds = <String>{'initial'};
    const terminalKinds = <String>{'terminal'};
    const errorStatuses = <String>{'error'};
    const statusIcons = <String, IconData>{
      'error': Icons.error_outline,
      'done': Icons.check_circle_outline,
      'working': Icons.bolt_outlined,
      'active': Icons.bolt_outlined,
    };

    final isInitial = initialKinds.contains(node.kind);
    final isTerminal = terminalKinds.contains(node.kind);
    final isError = errorStatuses.contains(node.status);

    final borderColor = selected
        ? colors.primary
        : isError
        ? colors.error
        : colors.outlineVariant;
    final radius = isInitial || isTerminal ? 20.0 : 10.0;

    final statusIcon =
        statusIcons[node.status] ??
        (isInitial
            ? Icons.play_circle_outline
            : isTerminal
            ? Icons.stop_circle_outlined
            : Icons.circle_outlined);

    final iconColor = isError
        ? colors.error
        : selected || isInitial
        ? colors.primary
        : colors.onSurfaceVariant;

    return Material(
      color: colors.surface,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(radius),
        side: BorderSide(color: borderColor, width: selected ? 1.5 : 1.0),
      ),
      child: InkWell(
        borderRadius: BorderRadius.circular(radius),
        onTap: onTap,
        child: Padding(
          padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 10),
          child: Row(
            children: [
              Icon(statusIcon, size: 16, color: iconColor),
              const SizedBox(width: 8),
              Expanded(
                child: Column(
                  mainAxisAlignment: MainAxisAlignment.center,
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      node.label,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: theme.textTheme.labelMedium?.copyWith(
                        fontWeight: FontWeight.w600,
                        color: colors.onSurface,
                      ),
                    ),
                    if (node.subtitle != null && node.subtitle!.isNotEmpty)
                      Text(
                        node.subtitle!,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: theme.textTheme.labelSmall?.copyWith(
                          color: colors.onSurfaceVariant,
                        ),
                      ),
                  ],
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

class _DagEdgesPainter extends CustomPainter {
  const _DagEdgesPainter({
    required this.synapses,
    required this.centers,
    required this.nodeWidth,
    required this.nodeHeight,
    required this.edgeColor,
    required this.activeColor,
    required this.labelColor,
    required this.labelBg,
  });

  final List<BrainGraphSynapse> synapses;
  final Map<String, Offset> centers;
  final double nodeWidth;
  final double nodeHeight;
  final Color edgeColor;
  final Color activeColor;
  final Color labelColor;
  final Color labelBg;

  @override
  void paint(Canvas canvas, Size size) {
    final basePaint = Paint()
      ..style = PaintingStyle.stroke
      ..strokeWidth = 1.25
      ..color = edgeColor;
    final activePaint = Paint()
      ..style = PaintingStyle.stroke
      ..strokeWidth = 2.0
      ..color = activeColor;

    for (final edge in synapses) {
      final from = centers[edge.fromId];
      final to = centers[edge.toId];
      if (from == null || to == null) continue;

      final paint = edge.active ? activePaint : basePaint;
      if (edge.fromId == edge.toId) {
        final loopRect = Rect.fromCenter(
          center: Offset(from.dx, from.dy - nodeHeight / 2 - 14),
          width: 36,
          height: 24,
        );
        canvas.drawArc(loopRect, math.pi * 0.15, math.pi * 1.7, false, paint);
        continue;
      }

      final start = Offset(from.dx + nodeWidth / 2, from.dy);
      final end = Offset(to.dx - nodeWidth / 2, to.dy);
      final midX = (start.dx + end.dx) / 2;

      final path = Path()
        ..moveTo(start.dx, start.dy)
        ..cubicTo(midX, start.dy, midX, end.dy, end.dx, end.dy);
      canvas.drawPath(path, paint);

      final arrow = Path()
        ..moveTo(end.dx, end.dy)
        ..lineTo(end.dx - 7, end.dy - 4)
        ..lineTo(end.dx - 7, end.dy + 4)
        ..close();
      canvas.drawPath(
        arrow,
        Paint()
          ..style = PaintingStyle.fill
          ..color = paint.color,
      );
    }
  }

  @override
  bool shouldRepaint(_DagEdgesPainter oldDelegate) =>
      oldDelegate.synapses != synapses ||
      oldDelegate.centers != centers ||
      oldDelegate.edgeColor != edgeColor ||
      oldDelegate.activeColor != activeColor;
}
