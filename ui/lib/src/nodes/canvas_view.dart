import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:markdraw/markdraw.dart' as md;

import 'node_context.dart';

/// Renders a [CanvasViewNode] using the real [md.MarkdrawEditor] (package:markdraw ^0.2.0)
/// with bidirectional hydration and dispatch back to `IMarkdrawCanvas`.
Widget renderCanvasView(CanvasViewNode node, NodeContext ctx) =>
    MarkdrawCanvasViewWidget(
      key: ValueKey('canvas:${node.key}'),
      node: node,
      ctx: ctx,
    );

/// Live Markdraw editor surface backed by `package:markdraw` ^0.2.0.
class MarkdrawCanvasViewWidget extends StatefulWidget {
  const MarkdrawCanvasViewWidget({
    super.key,
    required this.node,
    required this.ctx,
  });

  final CanvasViewNode node;
  final NodeContext ctx;

  @override
  State<MarkdrawCanvasViewWidget> createState() =>
      _MarkdrawCanvasViewWidgetState();
}

class _MarkdrawCanvasViewWidgetState extends State<MarkdrawCanvasViewWidget> {
  late final md.MarkdrawController _controller = md.MarkdrawController();
  int _lastServerRevision = -1;
  bool _applyingServerState = false;

  @override
  void initState() {
    super.initState();
    _controller.addListener(_onControllerChanged);
    _hydrateFromNode(widget.node);
  }

  @override
  void didUpdateWidget(covariant MarkdrawCanvasViewWidget oldWidget) {
    super.didUpdateWidget(oldWidget);
    _hydrateFromNode(widget.node);
  }

  String _lastSyncedMarkdraw = '';

  void _hydrateFromNode(CanvasViewNode node) {
    if (node.revision == _lastServerRevision) {
      return;
    }
    _lastServerRevision = node.revision;
    _applyingServerState = true;
    try {
      final markdrawText = _serializeNodeToMarkdraw(node);
      _lastSyncedMarkdraw = markdrawText;
      if (markdrawText.isNotEmpty) {
        _controller.loadFromContent(markdrawText, 'canvas.markdraw');
      }
    } catch (_) {
      // Preserve current editor viewport/state if incoming text is partial.
    } finally {
      _applyingServerState = false;
    }
  }

  void _onControllerChanged() {
    if (_applyingServerState || !widget.ctx.interactive) {
      return;
    }
    try {
      final serialized = _controller.serializeScene().trim();
      if (serialized.isEmpty || serialized == _lastSyncedMarkdraw) {
        return;
      }
      _lastSyncedMarkdraw = serialized;
      final address = widget.ctx.childPath.isNotEmpty ? '.' : widget.node.key;
      widget.ctx.act(address, 'canvas.sync', <String, dynamic>{
        'revision': widget.node.revision,
        'markdraw': serialized,
      });
    } catch (_) {
      // Ignore transient serialization errors during in-progress strokes.
    }
  }

  static String _serializeNodeToMarkdraw(CanvasViewNode node) {
    final buffer = StringBuffer();
    for (final item in node.elements) {
      final label = item.label.replaceAll('"', '\\"');
      buffer.writeln(
        'rect id=${item.id} at ${item.x.round()},${item.y.round()} '
        'size ${item.width.round()}x${item.height.round()} "$label"',
      );
    }
    for (final edge in node.edges) {
      final label = edge.label == null
          ? ''
          : ' "${edge.label!.replaceAll('"', '\\"')}"';
      buffer.writeln('arrow from ${edge.fromNodeId} to ${edge.toNodeId}$label');
    }
    return buffer.toString().trim();
  }

  @override
  void dispose() {
    _controller.removeListener(_onControllerChanged);
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final title = (widget.ctx.childProps['title'] ?? '').toString().trim();
    return Semantics(
      container: true,
      label: title.isNotEmpty
          ? title
          : 'Markdraw canvas ${widget.node.key} (${widget.node.elements.length} elements)',
      child: LayoutBuilder(
        builder: (context, constraints) {
          final editor = md.MarkdrawEditor(controller: _controller);
          if (constraints.hasBoundedHeight) {
            return editor;
          }
          return SizedBox(height: 420, child: editor);
        },
      ),
    );
  }
}
