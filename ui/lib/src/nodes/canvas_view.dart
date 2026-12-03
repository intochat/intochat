import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:markdraw/markdraw.dart' as md;

import '../generated/node_commands.dart';
import '../primitives/display_primitives.dart';
import '../theme/ui_colors.dart';
import '../theme/ui_shadows.dart';
import '../theme/ui_theme.dart';
import '../theme/ui_tokens.dart';
import 'node_context.dart';

/// Renders a [CanvasViewNode] using the real [md.MarkdrawEditor] (package:markdraw ^0.2.0).
Widget renderCanvasView(CanvasViewNode node, NodeContext ctx) =>
    MarkdrawCanvasViewWidget(key: ValueKey('canvas:${node.key}'), node: node, ctx: ctx);

/// Live Markdraw editor surface backed by `package:markdraw` ^0.2.0.
class MarkdrawCanvasViewWidget extends StatefulWidget {
  const MarkdrawCanvasViewWidget({super.key, required this.node, required this.ctx});

  final CanvasViewNode node;
  final NodeContext ctx;

  @override
  State<MarkdrawCanvasViewWidget> createState() => _MarkdrawCanvasViewWidgetState();
}

class _MarkdrawCanvasViewWidgetState extends State<MarkdrawCanvasViewWidget> {
  late final md.MarkdrawController _controller = md.MarkdrawController();

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return md.MarkdrawEditor(controller: _controller);
  }
}

enum _CanvasToolMode { select, pan, connect }

/// Interactive diagram canvas widget backed by the `control.canvas` neuron.
///
/// Local camera pan and zoom are preserved across live server [CanvasViewNode]
/// updates so co-drawing patches never snap the user's viewport back to origin.
class CanvasViewWidget extends StatefulWidget {
  const CanvasViewWidget({super.key, required this.node, required this.ctx});

  final CanvasViewNode node;
  final NodeContext ctx;

  @override
  State<CanvasViewWidget> createState() => _CanvasViewWidgetState();
}

class _CanvasViewWidgetState extends State<CanvasViewWidget> {
  Offset _pan = Offset.zero;
  double _zoom = 1.0;
  _CanvasToolMode _mode = _CanvasToolMode.select;
  String? _localSelectedId;
  String? _connectSourceId;
  String? _draggingId;
  Offset _dragDelta = Offset.zero;
  bool _panningBackground = false;

  @override
  void didUpdateWidget(covariant CanvasViewWidget oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.node.key != widget.node.key) {
      _pan = Offset.zero;
      _zoom = 1.0;
      _connectSourceId = null;
      _draggingId = null;
      _dragDelta = Offset.zero;
    } else if (oldWidget.node.revision != widget.node.revision) {
      _draggingId = null;
      _dragDelta = Offset.zero;
    }
  }

  Offset _toCanvas(Offset local) => (local - _pan) / _zoom;

  CanvasElement? _hitTest(Offset canvasPoint) {
    // Hit test non-frame shapes first, then frames in reverse paint order.
    final elements = widget.node.elements;
    for (var i = elements.length - 1; i >= 0; i--) {
      final el = elements[i];
      if (el.shape == CanvasShape.frame) continue;
      if (_containsPoint(el, canvasPoint)) return el;
    }
    for (var i = elements.length - 1; i >= 0; i--) {
      final el = elements[i];
      if (el.shape == CanvasShape.frame && _containsPoint(el, canvasPoint)) {
        return el;
      }
    }
    return null;
  }

  bool _containsPoint(CanvasElement el, Offset p) =>
      p.dx >= el.x &&
      p.dx <= el.x + el.width &&
      p.dy >= el.y &&
      p.dy <= el.y + el.height;

  void _zoomBy(double factor) {
    setState(() {
      _zoom = (_zoom * factor).clamp(0.35, 3.0);
    });
  }

  void _resetCamera() {
    setState(() {
      _pan = Offset.zero;
      _zoom = 1.0;
    });
  }

  Future<void> _handleTapUp(TapUpDetails details, bool enabled) async {
    final hit = _hitTest(_toCanvas(details.localPosition));
    if (hit == null) {
      setState(() {
        _localSelectedId = null;
        _connectSourceId = null;
      });
      return;
    }

    if (_mode == _CanvasToolMode.connect && enabled) {
      final sourceId = _connectSourceId;
      if (sourceId == null) {
        setState(() {
          _connectSourceId = hit.id;
          _localSelectedId = hit.id;
        });
        return;
      }
      if (sourceId != hit.id) {
        final edgeId = 'edge-${widget.node.revision}-$sourceId-${hit.id}';
        setState(() {
          _connectSourceId = null;
          _localSelectedId = hit.id;
        });
        await actCanvasConnectEdge(
          widget.ctx,
          '.',
          id: edgeId,
          fromNodeId: sourceId,
          toNodeId: hit.id,
          label: null,
          directed: true,
        );
        return;
      }
    }

    setState(() {
      _localSelectedId = hit.id;
    });
    if (enabled) {
      await actCanvasSelect(widget.ctx, '.', id: hit.id);
    }
  }

  void _handlePanStart(DragStartDetails details, bool enabled) {
    if (_mode == _CanvasToolMode.select && enabled) {
      final hit = _hitTest(_toCanvas(details.localPosition));
      if (hit != null) {
        setState(() {
          _draggingId = hit.id;
          _localSelectedId = hit.id;
          _dragDelta = Offset.zero;
          _panningBackground = false;
        });
        return;
      }
    }
    setState(() {
      _draggingId = null;
      _dragDelta = Offset.zero;
      _panningBackground = true;
    });
  }

  void _handlePanUpdate(DragUpdateDetails details) {
    if (_draggingId != null) {
      setState(() {
        _dragDelta += details.delta / _zoom;
      });
    } else if (_panningBackground) {
      setState(() {
        _pan += details.delta;
      });
    }
  }

  Future<void> _handlePanEnd(DragEndDetails details, bool enabled) async {
    final draggedId = _draggingId;
    final delta = _dragDelta;
    setState(() {
      _panningBackground = false;
    });

    if (draggedId == null || !enabled || delta.distance < 2) {
      setState(() {
        _draggingId = null;
        _dragDelta = Offset.zero;
      });
      return;
    }

    CanvasElement? target;
    for (final el in widget.node.elements) {
      if (el.id == draggedId) {
        target = el;
        break;
      }
    }
    if (target == null) {
      setState(() {
        _draggingId = null;
        _dragDelta = Offset.zero;
      });
      return;
    }

    final nextX = target.x + delta.dx;
    final nextY = target.y + delta.dy;
    final outcome = await actCanvasUpdateElement(
      widget.ctx,
      '.',
      id: target.id,
      x: nextX,
      y: nextY,
      label: null,
      expectedRevision: widget.node.revision,
    );
    if (outcome != ActivationOutcome.accepted && mounted) {
      setState(() {
        _draggingId = null;
        _dragDelta = Offset.zero;
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    final props = CanvasProps.fromJson(widget.ctx.childProps);
    final enabled = props.isEnabled && widget.ctx.interactive;
    final selectedId =
        _localSelectedId ??
        props.selectedElementId ??
        widget.node.selectedElementId;
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);

    return Semantics(
      container: true,
      explicitChildNodes: true,
      label: controlNameOf(props.automationName, props.title, widget.node.key),
      enabled: enabled,
      child: LayoutBuilder(
        builder: (context, constraints) {
          final boundedHeight =
              constraints.hasBoundedHeight && constraints.maxHeight.isFinite;
          final viewport = GestureDetector(
            behavior: HitTestBehavior.opaque,
            onTapUp: (d) => _handleTapUp(d, enabled),
            onPanStart: (d) => _handlePanStart(d, enabled),
            onPanUpdate: _handlePanUpdate,
            onPanEnd: (d) => _handlePanEnd(d, enabled),
            child: ClipRect(
              child: Stack(
                fit: StackFit.expand,
                children: [
                  CustomPaint(
                    painter: _CanvasPainter(
                      elements: widget.node.elements,
                      edges: widget.node.edges,
                      selectedId: selectedId,
                      connectSourceId: _connectSourceId,
                      draggingId: _draggingId,
                      dragDelta: _dragDelta,
                      pan: _pan,
                      zoom: _zoom,
                      showGrid: props.showGrid,
                      colors: c,
                    ),
                    child: const SizedBox.expand(),
                  ),
                  for (final el in widget.node.elements)
                    Positioned(
                      left: el.x * _zoom + _pan.dx,
                      top: el.y * _zoom + _pan.dy,
                      width: math.max(1.0, el.width * _zoom),
                      height: math.max(1.0, el.height * _zoom),
                      child: IgnorePointer(
                        child: Semantics(
                          container: true,
                          identifier: 'canvas-node:${el.id}',
                          label:
                              '${el.label} (${el.x.round()},${el.y.round()})',
                          selected: selectedId == el.id,
                          child: const SizedBox.expand(),
                        ),
                      ),
                    ),
                ],
              ),
            ),
          );

          return Container(
            height: boundedHeight ? constraints.maxHeight : null,
            decoration: BoxDecoration(
              color: c.surfaceCard,
              borderRadius: BorderRadius.circular(tokens.card),
              border: Border.all(color: c.borderHairline),
              boxShadow: UiShadows.xs(c),
            ),
            clipBehavior: Clip.antiAlias,
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              mainAxisSize: boundedHeight ? MainAxisSize.max : MainAxisSize.min,
              children: [
                _CanvasHeader(
                  props: props,
                  node: widget.node,
                  zoom: _zoom,
                  mode: _mode,
                  connectSourceId: _connectSourceId,
                  enabled: enabled,
                  onSelectMode: (mode) => setState(() {
                    _mode = mode;
                    _connectSourceId = null;
                  }),
                  onZoomOut: () => _zoomBy(0.85),
                  onZoomIn: () => _zoomBy(1.18),
                  onResetCamera: _resetCamera,
                  onClear: enabled && widget.node.elements.isNotEmpty
                      ? () => actCanvasClear(widget.ctx, '.')
                      : null,
                ),
                if (widget.node.error != null && widget.node.error!.isNotEmpty)
                  Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 12,
                      vertical: 8,
                    ),
                    color: c.errorBg,
                    child: Text(
                      widget.node.error!,
                      style: UiType.textStyle(12, color: c.error),
                    ),
                  ),
                if (boundedHeight)
                  Expanded(child: viewport)
                else
                  SizedBox(height: 420, child: viewport),
              ],
            ),
          );
        },
      ),
    );
  }
}

class _CanvasHeader extends StatelessWidget {
  const _CanvasHeader({
    required this.props,
    required this.node,
    required this.zoom,
    required this.mode,
    required this.connectSourceId,
    required this.enabled,
    required this.onSelectMode,
    required this.onZoomOut,
    required this.onZoomIn,
    required this.onResetCamera,
    required this.onClear,
  });

  final CanvasProps props;
  final CanvasViewNode node;
  final double zoom;
  final _CanvasToolMode mode;
  final String? connectSourceId;
  final bool enabled;
  final ValueChanged<_CanvasToolMode> onSelectMode;
  final VoidCallback onZoomOut;
  final VoidCallback onZoomIn;
  final VoidCallback onResetCamera;
  final VoidCallback? onClear;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 9),
      decoration: BoxDecoration(
        color: c.surfaceElevated,
        border: Border(bottom: BorderSide(color: c.borderHairline)),
      ),
      child: Wrap(
        spacing: 8,
        runSpacing: 6,
        crossAxisAlignment: WrapCrossAlignment.center,
        alignment: WrapAlignment.spaceBetween,
        children: [
          Wrap(
            spacing: 8,
            runSpacing: 4,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              Icon(LucideIcons.penTool, size: 15, color: c.accent),
              Text(
                props.title,
                style: UiType.textStyle(
                  13,
                  weight: FontWeight.w600,
                  color: c.textStrong,
                ),
              ),
              if (props.document.isNotEmpty)
                TagPill(
                  label: props.document,
                  tone: TagTone.neutral,
                  icon: LucideIcons.fileCode,
                ),
              TagPill(label: 'rev ${node.revision}', tone: TagTone.accent),
              if (connectSourceId != null)
                TagPill(
                  label: 'Pick target from $connectSourceId',
                  tone: TagTone.working,
                ),
            ],
          ),
          Wrap(
            spacing: 4,
            runSpacing: 4,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              _ModeChip(
                label: 'Select',
                icon: LucideIcons.mousePointer,
                active: mode == _CanvasToolMode.select,
                onTap: () => onSelectMode(_CanvasToolMode.select),
              ),
              _ModeChip(
                label: 'Pan',
                icon: LucideIcons.hand,
                active: mode == _CanvasToolMode.pan,
                onTap: () => onSelectMode(_CanvasToolMode.pan),
              ),
              if (enabled)
                _ModeChip(
                  label: 'Connect',
                  icon: LucideIcons.arrowUpRight,
                  active: mode == _CanvasToolMode.connect,
                  onTap: () => onSelectMode(_CanvasToolMode.connect),
                ),
              const SizedBox(width: 6),
              _ModeChip(
                label: '-',
                icon: LucideIcons.zoomOut,
                active: false,
                onTap: onZoomOut,
              ),
              _ModeChip(
                label: '${(zoom * 100).round()}%',
                icon: null,
                active: false,
                onTap: onResetCamera,
              ),
              _ModeChip(
                label: '+',
                icon: LucideIcons.zoomIn,
                active: false,
                onTap: onZoomIn,
              ),
              if (onClear != null)
                _ModeChip(
                  label: 'Clear',
                  icon: LucideIcons.trash2,
                  active: false,
                  onTap: onClear!,
                ),
            ],
          ),
        ],
      ),
    );
  }
}

class _ModeChip extends StatelessWidget {
  const _ModeChip({
    required this.label,
    required this.icon,
    required this.active,
    required this.onTap,
  });

  final String label;
  final IconData? icon;
  final bool active;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return InkWell(
      borderRadius: BorderRadius.circular(6),
      onTap: onTap,
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
        decoration: BoxDecoration(
          color: active ? c.accentTint : c.surfaceCard,
          borderRadius: BorderRadius.circular(6),
          border: Border.all(color: active ? c.accentBorder : c.borderHairline),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            if (icon != null) ...[
              Icon(icon, size: 12, color: active ? c.accent : c.textMuted),
              const SizedBox(width: 4),
            ],
            Text(
              label,
              style: UiType.textStyle(
                11.5,
                weight: active ? FontWeight.w600 : FontWeight.w500,
                color: active ? c.accentCopy : c.textBody,
                tnum: true,
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _CanvasPainter extends CustomPainter {
  _CanvasPainter({
    required this.elements,
    required this.edges,
    required this.selectedId,
    required this.connectSourceId,
    required this.draggingId,
    required this.dragDelta,
    required this.pan,
    required this.zoom,
    required this.showGrid,
    required this.colors,
  });

  final List<CanvasElement> elements;
  final List<CanvasEdge> edges;
  final String? selectedId;
  final String? connectSourceId;
  final String? draggingId;
  final Offset dragDelta;
  final Offset pan;
  final double zoom;
  final bool showGrid;
  final UiColors colors;

  @override
  void paint(Canvas canvas, Size size) {
    final bgPaint = Paint()..color = colors.surfaceSunk;
    canvas.drawRect(Offset.zero & size, bgPaint);

    if (showGrid) {
      _paintGrid(canvas, size);
    }

    canvas.save();
    canvas.translate(pan.dx, pan.dy);
    canvas.scale(zoom, zoom);

    final byId = <String, Rect>{};
    for (final el in elements) {
      final offset = el.id == draggingId ? dragDelta : Offset.zero;
      byId[el.id] = Rect.fromLTWH(
        el.x + offset.dx,
        el.y + offset.dy,
        el.width,
        el.height,
      );
    }

    // 1. Frames first (background groups).
    for (final el in elements) {
      if (el.shape == CanvasShape.frame) {
        _paintElement(canvas, el, byId[el.id]!);
      }
    }

    // 2. Connector edges.
    for (final edge in edges) {
      final fromRect = byId[edge.fromNodeId];
      final toRect = byId[edge.toNodeId];
      if (fromRect != null && toRect != null) {
        _paintEdge(canvas, edge, fromRect, toRect);
      }
    }

    // 3. Foreground shapes.
    for (final el in elements) {
      if (el.shape != CanvasShape.frame) {
        _paintElement(canvas, el, byId[el.id]!);
      }
    }

    canvas.restore();
  }

  void _paintGrid(Canvas canvas, Size size) {
    final step = 24.0 * zoom;
    if (step < 8) return;
    final dotPaint = Paint()
      ..color = colors.borderHairline.withValues(alpha: 0.7)
      ..strokeWidth = 1;
    final startX = pan.dx % step;
    final startY = pan.dy % step;
    for (double x = startX; x < size.width; x += step) {
      for (double y = startY; y < size.height; y += step) {
        canvas.drawCircle(Offset(x, y), 1.0, dotPaint);
      }
    }
  }

  void _paintElement(Canvas canvas, CanvasElement el, Rect rect) {
    final isSelected = el.id == selectedId || el.id == connectSourceId;
    final accent = _parseHexColor(el.color) ?? colors.accent;
    final strokeColor = isSelected ? colors.accent : accent;

    final fillPaint = Paint()
      ..style = PaintingStyle.fill
      ..color = switch (el.shape) {
        CanvasShape.frame => colors.surfaceElevated.withValues(alpha: 0.45),
        CanvasShape.note => colors.workingBg,
        CanvasShape.text => UiColors.transparent,
        _ => colors.surfaceCard,
      };

    final strokePaint = Paint()
      ..style = PaintingStyle.stroke
      ..strokeWidth = isSelected ? 2.4 : 1.6
      ..color = strokeColor;

    switch (el.shape) {
      case CanvasShape.ellipse:
        canvas.drawOval(rect, fillPaint);
        canvas.drawOval(rect, strokePaint);
      case CanvasShape.diamond:
        final path = Path()
          ..moveTo(rect.center.dx, rect.top)
          ..lineTo(rect.right, rect.center.dy)
          ..lineTo(rect.center.dx, rect.bottom)
          ..lineTo(rect.left, rect.center.dy)
          ..close();
        canvas.drawPath(path, fillPaint);
        canvas.drawPath(path, strokePaint);
      case CanvasShape.frame:
        final rrect = RRect.fromRectAndRadius(rect, const Radius.circular(12));
        canvas.drawRRect(rrect, fillPaint);
        canvas.drawRRect(rrect, strokePaint);
      case CanvasShape.text:
        if (isSelected) {
          canvas.drawRect(rect, strokePaint);
        }
      case CanvasShape.rect || CanvasShape.note || CanvasShape.freedraw:
        final rrect = RRect.fromRectAndRadius(rect, const Radius.circular(10));
        canvas.drawRRect(rrect, fillPaint);
        canvas.drawRRect(rrect, strokePaint);
    }

    final textPainter = TextPainter(
      text: TextSpan(
        text: el.label,
        style: UiType.textStyle(
          el.shape == CanvasShape.frame ? 11.5 : 12.5,
          weight: el.shape == CanvasShape.frame
              ? FontWeight.w600
              : FontWeight.w500,
          color: el.shape == CanvasShape.frame
              ? colors.textMuted
              : colors.textStrong,
        ),
      ),
      textDirection: TextDirection.ltr,
      maxLines: 3,
      ellipsis: '...',
      textAlign: el.shape == CanvasShape.frame
          ? TextAlign.left
          : TextAlign.center,
    )..layout(maxWidth: math.max(24, rect.width - 16));

    final labelOffset = el.shape == CanvasShape.frame
        ? Offset(rect.left + 12, rect.top + 8)
        : Offset(
            rect.center.dx - textPainter.width / 2,
            rect.center.dy - textPainter.height / 2,
          );
    textPainter.paint(canvas, labelOffset);
  }

  void _paintEdge(Canvas canvas, CanvasEdge edge, Rect from, Rect to) {
    final start = _edgeAnchor(from, to.center);
    final end = _edgeAnchor(to, from.center);

    final linePaint = Paint()
      ..color = colors.textMuted
      ..strokeWidth = 1.8
      ..style = PaintingStyle.stroke;

    canvas.drawLine(start, end, linePaint);

    if (edge.directed) {
      final angle = math.atan2(end.dy - start.dy, end.dx - start.dx);
      const arrowSize = 9.0;
      final p1 = Offset(
        end.dx - arrowSize * math.cos(angle - math.pi / 6),
        end.dy - arrowSize * math.sin(angle - math.pi / 6),
      );
      final p2 = Offset(
        end.dx - arrowSize * math.cos(angle + math.pi / 6),
        end.dy - arrowSize * math.sin(angle + math.pi / 6),
      );
      final arrowPath = Path()
        ..moveTo(end.dx, end.dy)
        ..lineTo(p1.dx, p1.dy)
        ..lineTo(p2.dx, p2.dy)
        ..close();
      canvas.drawPath(
        arrowPath,
        Paint()
          ..color = colors.textMuted
          ..style = PaintingStyle.fill,
      );
    }

    if (edge.label != null && edge.label!.isNotEmpty) {
      final tp = TextPainter(
        text: TextSpan(
          text: edge.label,
          style: UiType.textStyle(
            11.5,
            weight: FontWeight.w500,
            color: colors.textBody,
          ),
        ),
        textDirection: TextDirection.ltr,
      )..layout(maxWidth: 140);

      final mid = Offset((start.dx + end.dx) / 2, (start.dy + end.dy) / 2);
      final pill = Rect.fromCenter(
        center: mid,
        width: tp.width + 12,
        height: tp.height + 6,
      );
      canvas.drawRRect(
        RRect.fromRectAndRadius(pill, const Radius.circular(6)),
        Paint()..color = colors.surfaceElevated,
      );
      canvas.drawRRect(
        RRect.fromRectAndRadius(pill, const Radius.circular(6)),
        Paint()
          ..color = colors.borderHairline
          ..style = PaintingStyle.stroke
          ..strokeWidth = 1,
      );
      tp.paint(canvas, Offset(mid.dx - tp.width / 2, mid.dy - tp.height / 2));
    }
  }

  Offset _edgeAnchor(Rect box, Offset toward) {
    final center = box.center;
    final dx = toward.dx - center.dx;
    final dy = toward.dy - center.dy;
    if (dx.abs() < 0.001 && dy.abs() < 0.001) return center;
    final sx = dx == 0 ? double.infinity : (box.width / 2) / dx.abs();
    final sy = dy == 0 ? double.infinity : (box.height / 2) / dy.abs();
    final scale = math.min(sx, sy);
    return Offset(center.dx + dx * scale, center.dy + dy * scale);
  }

  static Color? _parseHexColor(String? raw) {
    if (raw == null) return null;
    final trimmed = raw.trim();
    if (!trimmed.startsWith('#')) return null;
    final hex = trimmed.substring(1);
    if (hex.length == 6) {
      final rgb = int.tryParse(hex, radix: 16);
      return rgb == null
          ? null
          : Color.fromARGB(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
    }
    if (hex.length == 8) {
      final argb = int.tryParse(hex, radix: 16);
      return argb == null ? null : Color(argb);
    }
    return null;
  }

  @override
  bool shouldRepaint(covariant _CanvasPainter old) =>
      old.elements != elements ||
      old.edges != edges ||
      old.selectedId != selectedId ||
      old.connectSourceId != connectSourceId ||
      old.draggingId != draggingId ||
      old.dragDelta != dragDelta ||
      old.pan != pan ||
      old.zoom != zoom ||
      old.showGrid != showGrid ||
      old.colors != colors;
}
