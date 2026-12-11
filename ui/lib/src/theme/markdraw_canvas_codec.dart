import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

/// Bidirectional `.markdraw` document codec and theme formatting helpers
/// kept outside `lib/src/nodes/` so `canvas_view.dart` complies with House Rule #21.
abstract final class MarkdrawCanvasCodec {
  static const String syncSignal = 'canvas.sync';
  static const String defaultDocumentFilename = 'canvas.markdraw';
  static const String propTitleKey = 'title';
  static const String propDocumentKey = 'document';
  static const String propShowGridKey = 'showGrid';
  static const String dotTarget = '.';

  /// Formats a Flutter [Color] into a 6-digit `#rrggbb` CSS hex string.
  static String colorToHex(Color color) {
    final argb = color.toARGB32();
    final rgb = argb & 0x00FFFFFF;
    return '#${rgb.toRadixString(16).padLeft(6, '0')}';
  }

  /// Extracts a human display stem or filename from a workspace document path
  /// such as `/work/architecture.markdraw` -> `architecture.markdraw`.
  static String documentDisplayName(Map<String, dynamic> childProps) {
    final rawDoc = (childProps[propDocumentKey] ?? '').toString().trim();
    if (rawDoc.isNotEmpty) {
      final normalized = rawDoc.replaceAll('\\', '/');
      final slash = normalized.lastIndexOf('/');
      final baseName = slash >= 0 && slash + 1 < normalized.length
          ? normalized.substring(slash + 1)
          : normalized;
      if (baseName.isNotEmpty) {
        return baseName;
      }
    }
    final rawTitle = (childProps[propTitleKey] ?? '').toString().trim();
    return rawTitle;
  }

  /// Resolves the semantics label for a Markdraw canvas surface.
  static String semanticsLabel(
    CanvasViewNode node,
    Map<String, dynamic> childProps,
  ) {
    final title = (childProps[propTitleKey] ?? '').toString().trim();
    if (title.isNotEmpty) {
      return title;
    }
    return 'Markdraw canvas ${node.key} (${node.elements.length} elements)';
  }

  /// Whether the grid should be shown by default (`showGrid` prop, defaults true).
  static bool showGridFromProps(Map<String, dynamic> childProps) {
    final raw = childProps[propShowGridKey];
    if (raw is bool) return raw;
    return true;
  }

  /// Builds the action payload for `canvas.sync`.
  static Map<String, dynamic> buildSyncPayload(int revision, String markdraw) =>
      <String, dynamic>{'revision': revision, 'markdraw': markdraw};

  /// Serializes a [CanvasViewNode] into a complete fenced `.markdraw` document
  /// accepted by `package:markdraw`'s `DocumentParser.parse(...)`, preserving
  /// frontmatter (`background`, `grid`, `name`), shape kinds (`frame`, `rect`,
  /// `diamond`, `ellipse`, `text`, `freedraw`), colors, fills, rounded corners,
  /// bound text colors, and directed/undirected connector bindings.
  static String serializeCanvasNode(
    CanvasViewNode node, {
    required String backgroundHex,
    required bool isDark,
    required bool showGrid,
    String? documentName,
  }) {
    final buffer = StringBuffer()
      ..writeln('---')
      ..writeln('markdraw: 1')
      ..writeln('background: "$backgroundHex"');
    if (showGrid) {
      buffer.writeln('grid: 20');
    }
    if (documentName != null && documentName.trim().isNotEmpty) {
      buffer.writeln('name: "${_escapeQuoted(documentName.trim())}"');
    }
    buffer
      ..writeln('---')
      ..writeln()
      ..writeln('```markdraw');

    final textColorHex = isDark ? '#f8fafc' : '#0f172a';
    final frames = <CanvasElement>[];
    final shapes = <CanvasElement>[];

    for (final item in node.elements) {
      if (item.shape == CanvasShape.frame) {
        frames.add(item);
      } else {
        shapes.add(item);
      }
    }

    for (final item in [...frames, ...shapes]) {
      buffer.writeln(
        _serializeElement(item, isDark: isDark, textColorHex: textColorHex),
      );
    }

    for (final edge in node.edges) {
      buffer.writeln(
        _serializeEdge(edge, isDark: isDark, textColorHex: textColorHex),
      );
    }

    buffer.writeln('```');
    return buffer.toString().trim();
  }

  static String _serializeElement(
    CanvasElement item, {
    required bool isDark,
    required String textColorHex,
  }) {
    final x = item.x.round();
    final y = item.y.round();
    final w = item.width.round() < 24 ? 160 : item.width.round();
    final h = item.height.round() < 20 ? 64 : item.height.round();
    final label = _escapeQuoted(item.label);
    final stroke = _strokeForElement(item, isDark: isDark);

    return switch (item.shape) {
      CanvasShape.frame =>
        'frame id=${item.id} "$label" at $x,$y ${w}x$h color=$stroke stroke-width=1.5 roughness=0',
      CanvasShape.diamond =>
        'diamond id=${item.id} "$label" at $x,$y ${w}x$h '
            'fill=${_fillForStroke(stroke, isDark: isDark)} color=$stroke '
            'text-color=$textColorHex text-font=normal text-size=s roughness=0',
      CanvasShape.ellipse =>
        'ellipse id=${item.id} "$label" at $x,$y ${w}x$h '
            'fill=${_fillForStroke(stroke, isDark: isDark)} color=$stroke '
            'text-color=$textColorHex text-font=normal text-size=s roughness=0',
      CanvasShape.text =>
        'text id=${item.id} "$label" at $x,$y ${w}x$h '
            'color=$textColorHex font=normal size=s',
      CanvasShape.freedraw =>
        'freedraw id=${item.id} '
            'points=[$x,${y + (h ~/ 2)} ${x + (w ~/ 3)},$y ${x + ((w * 2) ~/ 3)},${y + h} ${x + w},${y + (h ~/ 2)}] '
            'color=$stroke stroke-width=2.5',
      CanvasShape.note =>
        'rect id=${item.id} "$label" at $x,$y ${w}x$h '
            'fill=${isDark ? '#3f2e08' : '#fef3c7'} color=#f59e0b '
            'text-color=$textColorHex text-font=normal text-size=s rounded=8 roughness=0',
      CanvasShape.rect =>
        'rect id=${item.id} "$label" at $x,$y ${w}x$h '
            'fill=${_fillForStroke(stroke, isDark: isDark)} color=$stroke '
            'text-color=$textColorHex text-font=normal text-size=s rounded=12 roughness=0',
    };
  }

  static String _serializeEdge(
    CanvasEdge edge, {
    required bool isDark,
    required String textColorHex,
  }) {
    final stroke = isDark ? '#94a3b8' : '#475569';
    final endArrow = edge.directed ? '' : ' end-arrow=none';
    final labelPart = (edge.label == null || edge.label!.trim().isEmpty)
        ? ''
        : ' "${_escapeQuoted(edge.label!.trim())}" text-color=$textColorHex text-font=normal text-size=s';
    return 'arrow id=${edge.id}$labelPart from ${edge.fromNodeId} to ${edge.toNodeId}$endArrow color=$stroke roughness=0';
  }

  static String _strokeForElement(CanvasElement item, {required bool isDark}) {
    final raw = item.color?.trim() ?? '';
    if (raw.startsWith('#') && (raw.length == 7 || raw.length == 4)) {
      return raw.toLowerCase();
    }
    return switch (item.shape) {
      CanvasShape.frame => isDark ? '#475569' : '#94a3b8',
      CanvasShape.diamond => '#c084fc',
      CanvasShape.ellipse => '#10b981',
      CanvasShape.note => '#f59e0b',
      CanvasShape.freedraw => '#f59e0b',
      CanvasShape.text => isDark ? '#f8fafc' : '#0f172a',
      CanvasShape.rect => '#60a5fa',
    };
  }

  static String _fillForStroke(String strokeHex, {required bool isDark}) =>
      switch (strokeHex) {
        '#818cf8' => isDark ? '#1e1b4b' : '#eef2ff',
        '#34d399' => isDark ? '#064e3b' : '#ecfdf5',
        '#10b981' => isDark ? '#065f46' : '#d1fae5',
        '#60a5fa' || '#38bdf8' => isDark ? '#172554' : '#eff6ff',
        '#c084fc' => isDark ? '#3b0764' : '#faf5ff',
        '#f59e0b' => isDark ? '#422006' : '#fffbeb',
        _ => isDark ? '#1e293b' : '#f8fafc',
      };

  static String _escapeQuoted(String value) =>
      value.replaceAll('\\', '\\\\').replaceAll('"', "'");
}
