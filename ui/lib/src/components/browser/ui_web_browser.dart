import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import 'package:intochat_os_flutter_shell/intochat_os_ui.dart'
    show resolveArtCraftWebUrl;

import '../../primitives/actions/button.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import 'open_in_browser.dart';
import 'embedded_browser_stub.dart'
    if (dart.library.io) 'embedded_browser_windows.dart'
    if (dart.library.js_interop) 'embedded_browser_web.dart';

final class UiWebBrowser extends StatefulWidget {
  const UiWebBrowser({
    super.key,
    required this.part,
    this.height = 160,
    this.frameless = false,
    this.chrome = 'full',
    this.embedBlocked = false,
    this.onConnect,
    this.onDisconnect,
    this.onUnavailable,
    this.connection = '',
    this.error = '',
    this.actualUrl = '',
  });

  final UiWebBrowserPart part;
  final double? height;
  final bool frameless;
  final String chrome;

  /// The site refuses to be framed. Where the page would sit in a frame (the
  /// web shell) one "Open in browser" card stands in for it; a native web
  /// view still shows the page.
  final bool embedBlocked;
  bool get isFrameless =>
      frameless || chrome.trim().toLowerCase() == 'frameless';
  final Future<void> Function(int, String)? onConnect;
  final Future<void> Function(String)? onDisconnect;
  final Future<void> Function(String)? onUnavailable;
  final String connection;
  final String error;
  final String actualUrl;

  @override
  State<UiWebBrowser> createState() => _UiWebBrowserState();
}

class _UiWebBrowserState extends State<UiWebBrowser> {
  int _session = 0;

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final tokens = UiTokens.of(context);
    final connection = widget.connection.toLowerCase();
    final hasError = widget.error.isNotEmpty;
    var url = !kIsWeb && widget.actualUrl.isNotEmpty
        ? widget.actualUrl
        : widget.part.uri;
    if (kIsWeb) {
      final baseOrigin = IntoChatOSHostEnv.resolveUiBaseRaw();
      url = resolveArtCraftWebUrl(
        url,
        hint: '${widget.part.name} ${widget.part.title}',
        isWeb: kIsWeb,
        uiBaseOrigin: baseOrigin,
      );
      url = resolveEmbeddedBrowserWebUrl(
        url,
        uiBaseOrigin: baseOrigin,
        fallbackBase:
            (Uri.base.scheme == 'http' || Uri.base.scheme == 'https') &&
                Uri.base.host.isNotEmpty
            ? Uri.base
            : null,
      );
    }
    final placeholder = kIsWeb
        ? null
        : hasError
        ? widget.error
        : connection == 'waiting'
        ? 'Waiting for the page...'
        : null;

    if (widget.embedBlocked && kIsWeb) {
      return BlockedEmbedCard(
        key: Key('ui_webbrowser_blocked_${widget.part.name}'),
        title: widget.part.title,
        url: widget.part.uri,
        height: widget.height,
      );
    }

    final viewport = Stack(
      fit: StackFit.expand,
      children: [
        EmbeddedBrowser(
          // Reconnect replaces the native page and its marked connector session.
          key: ValueKey(_session),
          uri: url,
          onConnect: widget.onConnect,
          onDisconnect: widget.onDisconnect,
          onUnavailable: widget.onUnavailable,
        ),
        if (placeholder != null)
          ColoredBox(
            color: scheme.surface,
            child: Center(
              child: Padding(
                padding: EdgeInsets.all(tokens.spaceMedium),
                child: SelectableText(
                  placeholder,
                  textAlign: TextAlign.center,
                  style: TextStyle(color: scheme.onSurfaceVariant),
                ),
              ),
            ),
          ),
      ],
    );

    if (widget.isFrameless) {
      return Semantics(
        label: 'browser ${widget.part.title}',
        child: SizedBox(
          key: Key('ui_webbrowser_${widget.part.name}'),
          width: double.infinity,
          height: widget.height,
          child: viewport,
        ),
      );
    }

    return Semantics(
      label: 'browser ${widget.part.title}',
      child: DecoratedBox(
        key: Key('ui_webbrowser_${widget.part.name}'),
        decoration: BoxDecoration(
          color: scheme.surfaceContainerLow,
          borderRadius: BorderRadius.circular(tokens.surfaceRadius),
          border: Border.all(color: scheme.outlineVariant),
        ),
        child: SizedBox(
          height: widget.height,
          child: Padding(
            padding: EdgeInsets.all(tokens.spaceSmall),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    Expanded(
                      child: Text(
                        widget.part.title,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: TextStyle(
                          fontFamily: UiType.bodyFamily,
                          fontWeight: FontWeight.w600,
                          color: scheme.onSurface,
                        ),
                      ),
                    ),
                    if (kIsWeb)
                      Tooltip(
                        message: 'Interact with this page here. Browser automation requires the desktop app.',
                        child: Padding(
                          padding: EdgeInsets.all(tokens.spaceSmall),
                          child: Icon(
                            Icons.info_outline,
                            size: 16,
                            color: scheme.onSurfaceVariant,
                          ),
                        ),
                      ),
                    if (widget.onConnect != null || kIsWeb)
                      IconButton(
                        tooltip: 'Reconnect browser',
                        onPressed: () => setState(() => _session++),
                        icon: const Icon(Icons.refresh),
                      ),
                  ],
                ),
                SizedBox(height: tokens.spaceSmall),
                Expanded(child: viewport),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

final class UiWebBrowserPart {
  const UiWebBrowserPart({
    required this.name,
    required this.uri,
    required this.title,
  });

  static const kindName = 'webbrowser';

  final String name;
  final String uri;
  final String title;

  String get kind => kindName;

  String get copyText => uri;

  factory UiWebBrowserPart.fromMetadata(Map<String, dynamic> metadata) =>
      UiWebBrowserPart(
        name: metadata['name'] as String? ?? '',
        uri: metadata['uri'] as String? ?? '',
        title: metadata['title'] as String? ?? '',
      );

  Map<String, Object?> toMetadata() => {
    'kind': kindName,
    'name': name,
    'uri': uri,
    'title': title,
  };
}

/// Resolves same-origin root-relative paths (such as `/orleans#/overview`) to an
/// absolute HTTP/HTTPS URL when hosted in a web browser frame so `EmbeddedBrowser`
/// passes authority validation cleanly while continuing to reject non-HTTP schemes
/// and protocol-relative `//` URLs.
String resolveEmbeddedBrowserWebUrl(
  String rawUrl, {
  String? uiBaseOrigin,
  Uri? fallbackBase,
}) {
  final trimmed = rawUrl.trim();
  if (!trimmed.startsWith('/') || trimmed.startsWith('//')) {
    return rawUrl;
  }
  for (final candidate in <Uri?>[
    if (uiBaseOrigin != null && uiBaseOrigin.trim().isNotEmpty)
      Uri.tryParse(uiBaseOrigin.trim()),
    fallbackBase,
  ]) {
    if (candidate != null &&
        candidate.hasAuthority &&
        candidate.host.isNotEmpty &&
        (candidate.scheme == 'http' || candidate.scheme == 'https')) {
      final portSuffix = candidate.hasPort ? ':${candidate.port}' : '';
      return '${candidate.scheme}://${candidate.host}$portSuffix$trimmed';
    }
  }
  return rawUrl;
}

/// The one card a window shows instead of a site that refuses to be framed.
final class BlockedEmbedCard extends StatelessWidget {
  const BlockedEmbedCard({
    super.key,
    required this.title,
    required this.url,
    this.height,
  });

  final String title;
  final String url;
  final double? height;

  @override
  Widget build(BuildContext context) {
    // On the kit (DESIGN 2, 8.2, 11.1): page and card surfaces, a hairline, the initial on an ink tile (the accent is for
    // action only), and the kit's primary button.
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final initial = title.trim().isEmpty ? '?' : title.trim()[0].toUpperCase();
    return SizedBox(
      width: double.infinity,
      height: height,
      child: ColoredBox(
        color: c.surfacePage,
        child: Center(
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 360),
            child: DecoratedBox(
              decoration: BoxDecoration(
                color: c.surfaceCard,
                borderRadius: BorderRadius.circular(tokens.card),
                border: Border.all(color: c.borderHairline),
              ),
              child: Padding(
                padding: const EdgeInsets.fromLTRB(28, 24, 28, 24),
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Container(
                      width: 44,
                      height: 44,
                      alignment: Alignment.center,
                      decoration: BoxDecoration(
                        color: c.surfaceInk,
                        borderRadius: BorderRadius.circular(12),
                      ),
                      child: Text(
                        initial,
                        style: UiType.textStyle(
                          20,
                          weight: FontWeight.w700,
                          color: c.onInk,
                        ),
                      ),
                    ),
                    const SizedBox(height: 12),
                    Text(
                      "$title can't open inside IntoChat",
                      textAlign: TextAlign.center,
                      style: UiType.textStyle(
                        15,
                        weight: FontWeight.w600,
                        color: c.textStrong,
                      ),
                    ),
                    const SizedBox(height: 4),
                    Text(
                      'The site blocks embedding. It opens in your browser instead.',
                      textAlign: TextAlign.center,
                      style: UiType.textStyle(13.5, color: c.textMuted),
                    ),
                    const SizedBox(height: 16),
                    UiMixButton.preset(
                      key: const ValueKey('blocked-embed-open-in-browser'),
                      label: 'Open in browser',
                      style: UiMixButtonStyle.primary,
                      iconData: LucideIcons.externalLink,
                      onPressed: () => openInBrowser(url),
                    ),
                  ],
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}
