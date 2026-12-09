import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import 'stage_controller.dart';
import 'stage_models.dart';

const double _nodeWidth = 156;
const double _nodeHeight = 60;

/// The stage canvas. One scene at every size: positions are normalised and the
/// painter resolves them against the current viewport.
final class StageCanvas extends StatelessWidget {
  const StageCanvas({super.key, required this.controller});

  final StageController controller;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return LayoutBuilder(
      builder: (context, constraints) {
        final size = Size(constraints.maxWidth, constraints.maxHeight);
        final compact = size.width < 560;
        final positions = <String, Offset>{
          for (final node in [...controller.nodes, ...controller.ghostNodes])
            node.id: compact
                ? _compactPosition(node.id, node)
                : Offset(node.x, node.y),
        };
        final nodeWidth = compact ? 128.0 : _nodeWidth;
        return ColoredBox(
          color: c.surfacePage,
          child: Stack(
            clipBehavior: Clip.none,
            children: [
              Positioned.fill(
                child: CustomPaint(
                  painter: _CanvasPainter(
                    nodes: [...controller.nodes, ...controller.ghostNodes],
                    edges: [...controller.edges, ...controller.ghostEdges],
                    positions: positions,
                    colors: c,
                  ),
                ),
              ),
              for (final node in controller.nodes)
                _positionedNode(
                  context,
                  node,
                  size,
                  positions: positions,
                  width: nodeWidth,
                  ghost: false,
                ),
              for (final node in controller.ghostNodes)
                _positionedNode(
                  context,
                  node,
                  size,
                  positions: positions,
                  width: nodeWidth,
                  ghost: true,
                ),
              _PresenceCursor(
                left:
                    (positions['agent']?.dx ?? .50) * size.width +
                    (compact ? 30 : 58),
                top: (positions['agent']?.dy ?? .27) * size.height - 34,
                label: 'Ino',
                tone: CanvasTone.done,
                avatar: 'IN',
              ),
              if (controller.inoDrawing)
                _PresenceCursor(
                  left: (positions['queue']?.dx ?? .50) * size.width - 34,
                  top: (positions['queue']?.dy ?? .47) * size.height - 26,
                  label: 'Ino is drawing…',
                  tone: CanvasTone.accent,
                  avatar: 'IN',
                ),
              _PresenceCursor(
                left:
                    (positions['files']?.dx ?? .64) * size.width -
                    (compact ? 10 : 0),
                top: (positions['files']?.dy ?? .40) * size.height + 28,
                label: 'Maya',
                tone: CanvasTone.neutral,
                avatar: 'MK',
              ),
            ],
          ),
        );
      },
    );
  }

  Offset _compactPosition(String id, CanvasNode node) => switch (id) {
    'gateway' => const Offset(.27, .20),
    'agent' => const Offset(.73, .20),
    'files' => const Offset(.27, .46),
    'queue' => const Offset(.73, .46),
    'markdraw' => const Offset(.27, .72),
    'artcraft' => const Offset(.73, .72),
    _ => Offset(node.x, node.y),
  };

  Widget _positionedNode(
    BuildContext context,
    CanvasNode node,
    Size size, {
    required Map<String, Offset> positions,
    required double width,
    required bool ghost,
  }) {
    final position = positions[node.id] ?? Offset(node.x, node.y);
    final left = (position.dx * size.width - width / 2)
        .clamp(8.0, math.max(8.0, size.width - width - 8))
        .toDouble();
    final top = (position.dy * size.height - _nodeHeight / 2)
        .clamp(12.0, math.max(12.0, size.height - _nodeHeight - 12))
        .toDouble();
    return Positioned(
      left: left,
      top: top,
      width: width,
      height: _nodeHeight,
      child: GestureDetector(
        behavior: HitTestBehavior.opaque,
        onTap: ghost ? null : () => controller.selectNode(node.id),
        onPanUpdate: ghost
            ? null
            : (details) => controller.moveNode(
                node.id,
                details.delta.dx / size.width,
                details.delta.dy / size.height,
              ),
        child: _CanvasNodeCard(
          node: node,
          selected: controller.selectedNodeId == node.id,
          ghost: ghost,
        ),
      ),
    );
  }
}

final class _CanvasNodeCard extends StatelessWidget {
  const _CanvasNodeCard({
    required this.node,
    required this.selected,
    required this.ghost,
  });

  final CanvasNode node;
  final bool selected;
  final bool ghost;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final (bg, border, fg) = switch (node.tone) {
      CanvasTone.accent => (c.accentTint, c.accent, c.accent),
      CanvasTone.done => (c.doneBg, c.done, c.done),
      CanvasTone.working => (c.workingBg, c.working, c.working),
      CanvasTone.neutral => (c.surfaceCard, c.borderInput, c.textStrong),
    };
    final icon = switch (node.id) {
      'gateway' => LucideIcons.globe,
      'agent' => LucideIcons.sparkles,
      'files' => LucideIcons.folder,
      'markdraw' => LucideIcons.penTool,
      'artcraft' => LucideIcons.layoutGrid,
      'queue' => LucideIcons.waypoints,
      _ => LucideIcons.box,
    };

    return Opacity(
      opacity: ghost ? .72 : 1,
      child: AnimatedContainer(
        duration: tokens.fast,
        curve: tokens.ease,
        padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 6),
        decoration: BoxDecoration(
          color: bg,
          borderRadius: BorderRadius.circular(tokens.button),
          border: Border.all(color: border, width: selected ? 2.4 : 1),
          boxShadow: selected
              ? [
                  BoxShadow(
                    color: c.accent.withValues(alpha: .18),
                    blurRadius: 16,
                    spreadRadius: 1,
                  ),
                ]
              : UiShadows.sm(c),
        ),
        child: Row(
          children: [
            Container(
              width: 28,
              height: 28,
              decoration: BoxDecoration(
                color: c.surfaceCard.withValues(alpha: ghost ? .6 : .85),
                borderRadius: BorderRadius.circular(tokens.xs),
                border: Border.all(color: c.borderHairline),
              ),
              child: Icon(icon, size: 14, color: fg),
            ),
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
                    style: UiType.textStyle(
                      12.5,
                      weight: FontWeight.w700,
                      color: c.textStrong,
                    ),
                  ),
                  Text(
                    ghost ? 'proposed' : node.detail,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      11.5,
                      color: ghost ? c.accent : c.textMuted,
                    ),
                  ),
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }
}

final class _PresenceCursor extends StatelessWidget {
  const _PresenceCursor({
    required this.left,
    required this.top,
    required this.label,
    required this.tone,
    required this.avatar,
  });

  final double left;
  final double top;
  final String label;
  final CanvasTone tone;
  final String avatar;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final fg = switch (tone) {
      CanvasTone.accent => c.accent,
      CanvasTone.done => c.done,
      CanvasTone.working => c.working,
      CanvasTone.neutral => c.textMuted,
    };
    return Positioned(
      left: left,
      top: top,
      child: IgnorePointer(
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 5, vertical: 2),
              decoration: BoxDecoration(
                color: fg,
                borderRadius: BorderRadius.circular(5),
              ),
              child: Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  Text(
                    avatar,
                    style: UiType.textStyle(
                      11.5,
                      weight: FontWeight.w700,
                      color: c.onAccent,
                    ),
                  ),
                  const SizedBox(width: 4),
                  Text(
                    label,
                    style: UiType.textStyle(
                      11.5,
                      weight: FontWeight.w600,
                      color: c.onAccent,
                    ),
                  ),
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }
}

final class _CanvasPainter extends CustomPainter {
  _CanvasPainter({
    required this.nodes,
    required this.edges,
    required this.positions,
    required this.colors,
  });

  final List<CanvasNode> nodes;
  final List<CanvasEdge> edges;
  final Map<String, Offset> positions;
  final UiColors colors;

  @override
  void paint(Canvas canvas, Size size) {
    _paintGrid(canvas, size);
    final byId = {for (final node in nodes) node.id: node};
    for (final edge in edges) {
      final from = byId[edge.from];
      final to = byId[edge.to];
      if (from == null || to == null) continue;
      _paintEdge(canvas, size, from, to, edge);
    }
  }

  void _paintGrid(Canvas canvas, Size size) {
    final paint = Paint()
      ..color = colors.borderHairline.withValues(alpha: .38)
      ..strokeWidth = 1;
    const step = 24.0;
    for (var x = 0.0; x < size.width; x += step) {
      canvas.drawLine(Offset(x, 0), Offset(x, size.height), paint);
    }
    for (var y = 0.0; y < size.height; y += step) {
      canvas.drawLine(Offset(0, y), Offset(size.width, y), paint);
    }
  }

  void _paintEdge(
    Canvas canvas,
    Size size,
    CanvasNode from,
    CanvasNode to,
    CanvasEdge edge,
  ) {
    final fromPosition = positions[from.id] ?? Offset(from.x, from.y);
    final toPosition = positions[to.id] ?? Offset(to.x, to.y);
    final start = Offset(
      fromPosition.dx * size.width,
      fromPosition.dy * size.height,
    );
    final end = Offset(toPosition.dx * size.width, toPosition.dy * size.height);
    final direction = end - start;
    if (direction.distance < 1) return;
    final unit = direction / direction.distance;
    final head = end - unit * 10;
    final paint = Paint()
      ..color = edge.ghost ? colors.accent : colors.borderInput
      ..strokeWidth = edge.ghost ? 1.6 : 1.2
      ..style = PaintingStyle.stroke;

    if (edge.ghost) {
      const dash = 7.0;
      const gap = 5.0;
      var travelled = 0.0;
      while (travelled < direction.distance - 12) {
        final a = start + unit * travelled;
        final b = start + unit * math.min(travelled + dash, direction.distance);
        canvas.drawLine(a, b, paint);
        travelled += dash + gap;
      }
    } else {
      canvas.drawLine(start, head, paint);
    }

    final left = Offset(-unit.dy, unit.dx) * 6;
    final tip = end;
    final arrow = Path()
      ..moveTo(tip.dx, tip.dy)
      ..lineTo(head.dx + left.dx, head.dy + left.dy)
      ..lineTo(head.dx - left.dx, head.dy - left.dy)
      ..close();
    canvas.drawPath(arrow, paint..style = PaintingStyle.fill);

    final label = edge.label;
    if (label != null && label.isNotEmpty) {
      final painter = TextPainter(
        text: TextSpan(
          text: label,
          style: TextStyle(
            color: colors.textMuted,
            fontSize: 11.5,
            background: Paint()..color = colors.surfacePage,
          ),
        ),
        textDirection: TextDirection.ltr,
      )..layout();
      final mid = Offset(
        (start.dx + end.dx) / 2 - painter.width / 2,
        (start.dy + end.dy) / 2 - painter.height / 2,
      );
      painter.paint(canvas, mid);
    }
  }

  @override
  bool shouldRepaint(covariant _CanvasPainter oldDelegate) => true;
}
