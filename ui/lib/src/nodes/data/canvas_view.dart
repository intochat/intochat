import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:markdraw/markdraw.dart' as md;

import '../../wire/codecs/markdraw_canvas_codec.dart';
import '../../theme/colors/ui_colors.dart';
import '../node_context.dart';

/// Renders a [CanvasViewNode] using the real [md.MarkdrawEditor] (package:markdraw ^0.2.0)
/// with OS-theme-matched dark/light canvas background, clean studio chrome,
/// and bidirectional hydration back to `IMarkdrawCanvas`.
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
  md.MarkdrawController? _controller;
  late md.MarkdrawEditorConfig _editorConfig;
  int _lastServerRevision = -1;
  bool _applyingServerState = false;
  bool _didInitialViewportFit = false;
  String _lastSyncedMarkdraw = '';
  String _activeBackgroundHex = '';
  String? _lastSelectedElementId;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    final isDark = Theme.of(context).brightness == Brightness.dark;
    final colors = UiColors.of(context);
    final targetBg = MarkdrawCanvasCodec.colorToHex(
      isDark ? colors.recessed : colors.page,
    );
    final defaultStroke = MarkdrawCanvasCodec.colorToHex(colors.strong);

    _editorConfig = md.MarkdrawEditorConfig(
      initialBackground: targetBg,
      initialStyle: md.ElementStyle(
        strokeColor: defaultStroke,
        roughness: 0.0,
        fontFamily: 'Inter',
      ),
      showMenu: false,
      showToolbar: widget.ctx.enabled,
      showPropertyPanel: widget.ctx.enabled,
      showZoomControls: true,
      showHelpButton: true,
      showLibraryPanel: false,
      showMarkdownButton: true,
    );

    if (_controller == null) {
      final ctrl = md.MarkdrawController(config: _editorConfig);
      _controller = ctrl;
      _activeBackgroundHex = targetBg;
      ctrl.addListener(_onControllerChanged);
      _hydrateFromNode(widget.node, isDark: isDark, force: true);
    } else if (_activeBackgroundHex != targetBg) {
      _activeBackgroundHex = targetBg;
      _hydrateFromNode(widget.node, isDark: isDark, force: true);
    }
  }

  @override
  void didUpdateWidget(covariant MarkdrawCanvasViewWidget oldWidget) {
    super.didUpdateWidget(oldWidget);
    final isDark = Theme.of(context).brightness == Brightness.dark;
    final docChanged =
        MarkdrawCanvasCodec.documentDisplayName(widget.ctx.childProps) !=
        MarkdrawCanvasCodec.documentDisplayName(oldWidget.ctx.childProps);
    if (docChanged) {
      _didInitialViewportFit = false;
    }
    _hydrateFromNode(widget.node, isDark: isDark, force: docChanged);
    _applyServerSelection(widget.node.selectedElementId);
  }

  void _hydrateFromNode(
    CanvasViewNode node, {
    required bool isDark,
    bool force = false,
  }) {
    final ctrl = _controller;
    if (ctrl == null) return;
    if (!force && node.revision == _lastServerRevision) {
      return;
    }
    _lastServerRevision = node.revision;
    _applyingServerState = true;
    try {
      final docName = MarkdrawCanvasCodec.documentDisplayName(
        widget.ctx.childProps,
      );
      final showGrid = MarkdrawCanvasCodec.showGridFromProps(
        widget.ctx.childProps,
      );
      final markdrawText = MarkdrawCanvasCodec.serializeCanvasNode(
        node,
        backgroundHex: _activeBackgroundHex,
        isDark: isDark,
        showGrid: showGrid,
        documentName: docName,
      );
      ctrl.loadFromContent(
        markdrawText,
        docName.isNotEmpty
            ? docName
            : MarkdrawCanvasCodec.defaultDocumentFilename,
      );
      _lastSyncedMarkdraw = ctrl.serializeScene().trim();
      _applyServerSelection(node.selectedElementId);
    } catch (_) {
      // Preserve current editor viewport/state if incoming text is partial.
    } finally {
      _applyingServerState = false;
    }
  }

  void _applyServerSelection(String? selectedId) {
    final ctrl = _controller;
    if (ctrl == null || selectedId == _lastSelectedElementId) return;
    _lastSelectedElementId = selectedId;
    if (selectedId == null || selectedId.isEmpty) return;

    _applyingServerState = true;
    try {
      final target = md.ElementId(selectedId);
      final exists = ctrl.editorState.scene.activeElements.any(
        (e) => e.id == target,
      );
      if (exists) {
        ctrl.applyResult(md.SetSelectionResult({target}));
      }
    } catch (_) {
      // Ignore selection mismatches on transient updates.
    } finally {
      _applyingServerState = false;
    }
  }

  void _onControllerChanged() {
    final ctrl = _controller;
    if (ctrl == null ||
        _applyingServerState ||
        !widget.ctx.interactive ||
        !widget.ctx.enabled) {
      return;
    }
    try {
      final serialized = ctrl.serializeScene().trim();
      if (serialized.isEmpty || serialized == _lastSyncedMarkdraw) {
        return;
      }
      _lastSyncedMarkdraw = serialized;
      final address = widget.ctx.childPath.isNotEmpty
          ? MarkdrawCanvasCodec.dotTarget
          : widget.node.key;
      widget.ctx.act(
        address,
        MarkdrawCanvasCodec.syncSignal,
        MarkdrawCanvasCodec.buildSyncPayload(widget.node.revision, serialized),
      );
    } catch (_) {
      // Ignore transient serialization errors during in-progress strokes.
    }
  }

  void _fitViewportOnce(Size size) {
    if (_didInitialViewportFit) return;
    final ctrl = _controller;
    if (ctrl == null || ctrl.editorState.scene.activeElements.isEmpty) return;
    if (size.width < 120 || size.height < 120) return;

    _didInitialViewportFit = true;
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted) return;
      final activeCtrl = _controller;
      if (activeCtrl == null) return;
      _applyingServerState = true;
      try {
        activeCtrl.zoomToFit(size);
        _lastSyncedMarkdraw = activeCtrl.serializeScene().trim();
      } catch (_) {
        // Keep default 100% viewport if bounds calculation cannot fit.
      } finally {
        _applyingServerState = false;
      }
    });
  }

  @override
  void dispose() {
    _controller?.removeListener(_onControllerChanged);
    _controller?.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final ctrl = _controller;
    if (ctrl == null) {
      return const SizedBox.shrink();
    }
    final isDark = Theme.of(context).brightness == Brightness.dark;
    final themeMode = isDark ? ThemeMode.dark : ThemeMode.light;

    return Semantics(
      container: true,
      label: MarkdrawCanvasCodec.semanticsLabel(
        widget.node,
        widget.ctx.childProps,
      ),
      child: LayoutBuilder(
        builder: (context, constraints) {
          final viewportWidth = constraints.hasBoundedWidth
              ? constraints.maxWidth
              : 960.0;
          final viewportHeight = constraints.hasBoundedHeight
              ? constraints.maxHeight
              : 420.0;
          _fitViewportOnce(Size(viewportWidth, viewportHeight));

          final editor = md.MarkdrawEditor(
            controller: ctrl,
            config: _editorConfig,
            currentThemeMode: themeMode,
          );
          if (constraints.hasBoundedHeight) {
            return editor;
          }
          return SizedBox(height: 420, child: editor);
        },
      ),
    );
  }
}
