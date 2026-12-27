import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'ic_web_viewport_stub.dart'
    if (dart.library.io) 'ic_web_viewport_io.dart'
    if (dart.library.js_interop) 'ic_web_viewport_web.dart';

/// Live embedded WebView2 (Windows) / iframe (Web) for `ViewportUiNode`
/// (Arc Browser, DevTools Embedded Inspector).
final class IcWebViewport extends StatefulWidget {
  const IcWebViewport({
    super.key,
    required this.title,
    this.url,
    this.baseUri,
    this.onPopOut,
  });

  final String title;
  final String? url;
  final Uri? baseUri;
  final VoidCallback? onPopOut;

  @override
  State<IcWebViewport> createState() => _IcWebViewportState();
}

final class _IcWebViewportState extends State<IcWebViewport> {
  int _reloadNonce = 0;

  String? _resolveHttpUrl() {
    final raw = widget.url?.trim() ?? '';
    if (raw.isEmpty) return null;
    if (raw.startsWith('http://') || raw.startsWith('https://')) return raw;
    if (raw.startsWith('/') && widget.baseUri != null) {
      final base = widget.baseUri.toString().replaceAll(
        RegExp(r'/+$'),
        '',
      );
      return '$base$raw';
    }
    return null;
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final httpUrl = _resolveHttpUrl();
    final displayUrl = widget.url?.trim() ?? '';

    return Container(
      decoration: BoxDecoration(
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Container(
            padding: EdgeInsets.symmetric(
              horizontal: t.space.p12,
              vertical: t.space.p8,
            ),
            decoration: BoxDecoration(
              color: t.colors.rail,
              borderRadius: BorderRadius.vertical(
                top: Radius.circular(t.radii.card),
              ),
              border: Border(bottom: BorderSide(color: t.colors.border)),
            ),
            child: Row(
              spacing: t.space.p8,
              children: [
                Expanded(
                  child: Text(
                    displayUrl.isNotEmpty ? displayUrl : widget.title,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.caption,
                  ),
                ),
                if (displayUrl.isNotEmpty)
                  IcIconButton(
                    icon: 'copy',
                    tooltip: 'Copy URL',
                    size: 26,
                    onPressed: () => unawaited(
                      Clipboard.setData(ClipboardData(text: displayUrl)),
                    ),
                  ),
                if (httpUrl != null)
                  IcIconButton(
                    icon: 'refresh-cw',
                    tooltip: 'Reload',
                    size: 26,
                    onPressed: () => setState(() => _reloadNonce++),
                  ),
              ],
            ),
          ),
          if (httpUrl != null)
            SizedBox(
              height: 460,
              child: KeyedSubtree(
                key: ValueKey('vp:$httpUrl:$_reloadNonce'),
                child: buildPlatformWebViewport(
                  title: widget.title,
                  url: httpUrl,
                  onReload: () => setState(() => _reloadNonce++),
                ),
              ),
            )
          else
            Padding(
              padding: EdgeInsets.all(t.space.p16),
              child: Row(
                spacing: t.space.p10,
                children: [
                  Expanded(
                    child: Text(
                      'Endpoint: ${displayUrl.isNotEmpty ? displayUrl : widget.title}',
                      style: t.type.bodyMuted,
                    ),
                  ),
                  if (widget.onPopOut != null)
                    IcButton(
                      label: 'Open',
                      icon: 'external-link',
                      size: IcControlSize.sm,
                      onPressed: widget.onPopOut,
                    ),
                ],
              ),
            ),
        ],
      ),
    );
  }
}
