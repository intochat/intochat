import 'dart:async';
import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../node_context.dart';

/// The journal tail a brain scene draws as live activity indicators.
class BrainSignals extends InheritedWidget {
  const BrainSignals({super.key, required this.signals, required super.child});

  final Stream<List<JournalTailSignal>> signals;

  static Stream<List<JournalTailSignal>>? of(BuildContext context) =>
      context.dependOnInheritedWidgetOfExactType<BrainSignals>()?.signals;

  @override
  bool updateShouldNotify(BrainSignals old) => old.signals != signals;
}

/// A synapse labelled `replay:<index>:<seq>:<alias>:<traceId>` is a step of the open trace's replay.
const brainReplayPrefix = 'replay:';

/// A single replay step parsed from a `replay:` synapse label.
@immutable
class ReplayStep {
  const ReplayStep({
    required this.index,
    required this.seq,
    required this.alias,
    required this.traceId,
    required this.fromId,
    required this.toId,
  });

  final int index;
  final int seq;
  final String alias;
  final String traceId;
  final String fromId;
  final String toId;
}

/// The ordered replay steps the view carries, and the active one (null while live).
({List<ReplayStep> steps, int? at}) brainReplay(BrainSceneNode node) {
  final steps = <ReplayStep>[];
  int? at;
  for (final edge in node.synapses) {
    final label = edge.signalLabel;
    if (label == null || !label.startsWith(brainReplayPrefix)) continue;
    final raw = label.substring(brainReplayPrefix.length);
    final c1 = raw.indexOf(':');
    final c2 = c1 >= 0 ? raw.indexOf(':', c1 + 1) : -1;
    final c3 = c2 >= 0 ? raw.indexOf(':', c2 + 1) : -1;
    if (c3 < 0) continue;
    final index = int.tryParse(raw.substring(0, c1));
    final seq = int.tryParse(raw.substring(c1 + 1, c2));
    if (index == null || seq == null) continue;
    steps.add(
      ReplayStep(
        index: index,
        seq: seq,
        alias: raw.substring(c2 + 1, c3),
        traceId: raw.substring(c3 + 1),
        fromId: edge.fromId,
        toId: edge.toId,
      ),
    );
    if (edge.active) at = index;
  }
  steps.sort((a, b) => a.index.compareTo(b.index));
  return (steps: steps, at: at);
}

/// Renders a [BrainSceneNode] as a crisp, auto-fitted native 2D layered DAG.
Widget renderBrainScene(BrainSceneNode node, NodeContext ctx) => LayoutBuilder(
  builder: (context, constraints) => SizedBox(
    height: constraints.hasBoundedHeight && constraints.maxHeight.isFinite
        ? constraints.maxHeight
        : 420,
    child: BrainSceneView(node: node, ctx: ctx),
  ),
);

/// Clean native 2D Sugiyama/layered DAG viewer using [InteractiveViewer] + [CustomPainter]
/// and compact `DESIGN.md`-compliant node cards (zero Flame overhead, zero overlap).
class BrainSceneView extends StatefulWidget {
  const BrainSceneView({
    super.key,
    required this.node,
    required this.ctx,
    this.signals,
  });

  final BrainSceneNode node;
  final NodeContext ctx;

  /// Optional journal tail stream; falls back to [BrainSignals] above when null.
  final Stream<List<JournalTailSignal>>? signals;

  @override
  State<BrainSceneView> createState() => BrainSceneViewState();
}

class BrainSceneViewState extends State<BrainSceneView> {
  static const double _nodeWidth = 176.0;
  static const double _nodeHeight = 68.0;
  static const double _canvasPad = 64.0;

  final TransformationController _transform = TransformationController();
  bool _fittedOnce = false;
  Size _lastViewport = Size.zero;

  @override
  void dispose() {
    _transform.dispose();
    super.dispose();
  }

  @override
  void didUpdateWidget(BrainSceneView oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.node.nodes.length != widget.node.nodes.length) {
      _fittedOnce = false;
    }
  }

  void _fitToViewport(Size viewport, Size contentSize) {
    if (viewport.width <= 0 ||
        viewport.height <= 0 ||
        contentSize.width <= 0 ||
        contentSize.height <= 0) {
      return;
    }
    final scaleX = viewport.width / contentSize.width;
    final scaleY = viewport.height / contentSize.height;
    final scale = math.min(1.0, math.min(scaleX, scaleY)).clamp(0.4, 1.0);
    final dx = (viewport.width - contentSize.width * scale) / 2.0;
    final dy = (viewport.height - contentSize.height * scale) / 2.0;
    _transform.value = Matrix4.identity()
      ..translateByDouble(dx, dy, 0.0, 1.0)
      ..scaleByDouble(scale, scale, 1.0, 1.0);
    _fittedOnce = true;
    _lastViewport = viewport;
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final colors = theme.colorScheme;
    final nodes = widget.node.nodes;
    final synapses = widget.node.synapses
        .where((e) => !(e.signalLabel?.startsWith(brainReplayPrefix) ?? false))
        .toList();

    if (nodes.isEmpty) {
      return Center(
        child: Text(
          'No states in graph',
          style: theme.textTheme.bodySmall?.copyWith(
            color: colors.onSurfaceVariant,
          ),
        ),
      );
    }

    // Compute bounding box from node coordinates.
    double minX = double.infinity;
    double minY = double.infinity;
    double maxX = double.negativeInfinity;
    double maxY = double.negativeInfinity;
    for (final n in nodes) {
      minX = math.min(minX, n.x);
      minY = math.min(minY, n.y);
      maxX = math.max(maxX, n.x + _nodeWidth);
      maxY = math.max(maxY, n.y + _nodeHeight);
    }

    final offsetX = -minX + _canvasPad;
    final offsetY = -minY + _canvasPad;
    final contentWidth = (maxX - minX) + _canvasPad * 2;
    final contentHeight = (maxY - minY) + _canvasPad * 2;
    final contentSize = Size(contentWidth, contentHeight);

    final centers = <String, Offset>{
      for (final n in nodes)
        n.id: Offset(
          n.x + offsetX + _nodeWidth / 2,
          n.y + offsetY + _nodeHeight / 2,
        ),
    };

    return LayoutBuilder(
      builder: (context, constraints) {
        final viewport = constraints.biggest;
        if (!_fittedOnce ||
            (_lastViewport.width - viewport.width).abs() +
                    (_lastViewport.height - viewport.height).abs() >
                40) {
          WidgetsBinding.instance.addPostFrameCallback((_) {
            if (mounted) _fitToViewport(viewport, contentSize);
          });
        }

        return ClipRect(
          child: ColoredBox(
            color: colors.surfaceContainerLowest,
            child: InteractiveViewer(
              transformationController: _transform,
              constrained: false,
              boundaryMargin: const EdgeInsets.all(240),
              minScale: 0.3,
              maxScale: 2.2,
              child: SizedBox(
                width: contentWidth,
                height: contentHeight,
                child: Stack(
                  clipBehavior: Clip.none,
                  children: [
                    Positioned.fill(
                      child: CustomPaint(
                        painter: _DagEdgesPainter(
                          synapses: synapses,
                          centers: centers,
                          nodeWidth: _nodeWidth,
                          nodeHeight: _nodeHeight,
                          edgeColor: colors.outlineVariant,
                          activeColor: colors.primary,
                          labelColor: colors.onSurfaceVariant,
                          labelBg: colors.surface,
                        ),
                      ),
                    ),
                    for (final n in nodes)
                      Positioned(
                        left: n.x + offsetX,
                        top: n.y + offsetY,
                        width: _nodeWidth,
                        height: _nodeHeight,
                        child: _DagNodeCard(
                          node: n,
                          selected: widget.node.selectedId == n.id,
                          onTap: () {
                            final cmd = n.select?.command ?? widget.node.select;
                            if (cmd != null) {
                              widget.ctx.act(cmd.target, cmd.signal, {
                                'id': n.id,
                                'uri': n.uri,
                              });
                            }
                          },
                        ),
                      ),
                  ],
                ),
              ),
            ),
          ),
        );
      },
    );
  }
}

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

      // Arrowhead at target left edge.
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
