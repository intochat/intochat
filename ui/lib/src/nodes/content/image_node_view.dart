import 'package:flutter/material.dart';
import 'package:flutter_svg/flutter_svg.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../core/ui_text_helpers.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';

Uri? resolveImageUri(String? url, {Uri? baseUri}) {
  final raw = url?.trim() ?? '';
  if (raw.isEmpty) return null;
  final uri = Uri.tryParse(raw);
  if (uri != null &&
      uri.host.isNotEmpty &&
      const {'http', 'https'}.contains(uri.scheme)) {
    return uri;
  }
  if (raw.startsWith('/')) {
    try {
      final base = baseUri ?? IntoChatOSHostEnv.requireUiBaseUri();
      return base.resolve(raw);
    } on StateError {
      return null;
    } on FormatException {
      return null;
    }
  }
  return null;
}

class ImageNodeView extends StatefulWidget {
  const ImageNodeView({
    super.key,
    required this.url,
    required this.caption,
    required this.height,
    required this.fit,
    this.baseUri,
  });

  final String url;
  final String caption;
  final double height;
  final BoxFit fit;
  final Uri? baseUri;

  @override
  State<ImageNodeView> createState() => _ImageNodeViewState();
}

class _ImageNodeViewState extends State<ImageNodeView> {
  final _transform = TransformationController();
  int _quarterTurns = 0;

  @override
  void didUpdateWidget(covariant ImageNodeView oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.url != widget.url) _reset();
  }

  @override
  void dispose() {
    _transform.dispose();
    super.dispose();
  }

  double get _scale => _transform.value.storage[0];

  void _reset() => setState(() {
    _transform.value = Matrix4.identity();
    _quarterTurns = 0;
  });

  void _zoomBy(double delta) => setState(() {
    final next = (_scale + delta).clamp(0.25, 4.0).toDouble();
    final t = _transform.value.getTranslation();
    _transform.value = Matrix4.diagonal3Values(next, next, 1.0)
      ..setTranslationRaw(t.x, t.y, t.z);
  });

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final url = widget.url.trim();
    final caption = widget.caption.trim();
    final height = widget.height > 0
        ? widget.height.clamp(80.0, 1200.0)
        : 320.0;
    final picture = _buildPicture(context, url, caption, widget.fit);

    Widget tool(String key, String tip, IconData icon, VoidCallback onTap) =>
        IconButton(
          key: ValueKey('image:$key'),
          tooltip: tip,
          icon: Icon(icon, size: 15, color: c.muted),
          visualDensity: VisualDensity.compact,
          padding: EdgeInsets.zero,
          constraints: const BoxConstraints(minWidth: 28, minHeight: 28),
          onPressed: onTap,
        );

    return Container(
      padding: const EdgeInsets.all(12),
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        borderRadius: BorderRadius.circular(tokens.surfaceRadius),
        border: Border.all(color: c.borderHairline),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: 8,
        children: [
          Row(
            children: [
              Icon(LucideIcons.image, size: 14, color: c.muted),
              const SizedBox(width: 6),
              Expanded(
                child: Text(
                  caption,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    12.5,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
              ),
              if (picture != null) ...[
                ValueListenableBuilder<Matrix4>(
                  valueListenable: _transform,
                  builder: (_, matrix, _) => Text(
                    '${(matrix.storage[0] * 100).round()}% · ${_quarterTurns * 90}°',
                    style: UiType.tabularStyle(12, color: c.muted),
                  ),
                ),
                const SizedBox(width: 4),
                tool(
                  'zoomOut',
                  'Zoom out',
                  LucideIcons.zoomOut,
                  () => _zoomBy(-0.25),
                ),
                tool(
                  'zoomIn',
                  'Zoom in',
                  LucideIcons.zoomIn,
                  () => _zoomBy(0.25),
                ),
                tool(
                  'rotate',
                  'Rotate right',
                  LucideIcons.rotateCw,
                  () => setState(() => _quarterTurns = (_quarterTurns + 1) % 4),
                ),
                tool('reset', 'Reset view', LucideIcons.refreshCcw, _reset),
              ],
            ],
          ),
          SizedBox(
            height: height,
            width: double.infinity,
            child: picture == null
                ? Center(
                    child: Text(
                      'No image preview available',
                      style: UiType.of(context).bodyMuted,
                    ),
                  )
                : ClipRRect(
                    borderRadius: BorderRadius.circular(8),
                    child: InteractiveViewer(
                      transformationController: _transform,
                      minScale: 0.25,
                      maxScale: 4.0,
                      child: RotatedBox(
                        quarterTurns: _quarterTurns,
                        child: picture,
                      ),
                    ),
                  ),
          ),
        ],
      ),
    );
  }

  Widget? _buildPicture(
    BuildContext context,
    String url,
    String caption,
    BoxFit fit,
  ) {
    if (url.isEmpty) return null;
    final c = UiColors.of(context);
    Widget failed(BuildContext _, Object _, StackTrace? _) =>
        Center(child: Icon(LucideIcons.imageOff, size: 32, color: c.muted));

    if (url.startsWith('data:image/')) {
      try {
        final data = Uri.parse(url).data;
        if (data == null) return null;
        final bytes = data.contentAsBytes();
        return data.mimeType.startsWith('image/svg')
            ? SvgPicture.memory(bytes, fit: fit)
            : Image.memory(
                bytes,
                fit: fit,
                filterQuality: FilterQuality.medium,
                semanticLabel: caption.isEmpty ? null : caption,
                errorBuilder: failed,
              );
      } catch (_) {
        return null;
      }
    }

    final remote = resolveImageUri(url, baseUri: widget.baseUri);
    if (remote == null) return null;
    final address = remote.toString();
    return isSvgUri(remote)
        ? SvgPicture.network(address, fit: fit)
        : Image.network(
            address,
            fit: fit,
            semanticLabel: caption.isEmpty ? null : caption,
            errorBuilder: failed,
          );
  }
}
