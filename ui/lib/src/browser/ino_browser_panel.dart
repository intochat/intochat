import 'dart:async';
import 'dart:convert';
import 'dart:io' show Platform;

import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:http/http.dart' as http;
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:webview_windows/webview_windows.dart';

import '../core/friendly_error_formatter.dart';
import '../design/artcraft_web_url.dart';
import '../primitives/primitives.dart';
import '../theme/colors/ui_colors.dart';
import '../theme/mix/ui_theme.dart';
import '../theme/tokens/ui_tokens.dart';

/// Built-in IntoChat browser panel for Ino & the user (`DESIGN.md` §13 & §21).
///
/// Uses native WebView2 on Windows desktop (no X-Frame-Options blocks for
/// Linear/GitHub/Gmail) and falls back to the server-side `IBrowserSession` API
/// on Web/other platforms.
class InoBrowserPanel extends StatefulWidget {
  const InoBrowserPanel({
    super.key,
    required this.apiBaseUrl,
    this.initialUrl = '',
  });

  final String apiBaseUrl;
  final String initialUrl;

  @override
  State<InoBrowserPanel> createState() => _InoBrowserPanelState();
}

class _InoBrowserPanelState extends State<InoBrowserPanel> {
  final TextEditingController _urlController = TextEditingController();
  final FocusNode _urlFocus = FocusNode(debugLabel: 'InoBrowserUrl');
  WebviewController? _winWebView;
  bool _winReady = false;
  String? _serverSessionId;
  String _snapshotTitle = '';
  List<Map<String, dynamic>> _snapshotLinks = const [];
  bool _loading = false;
  String? _error;
  bool _urlFocused = false;

  bool get _useWindowsWebView => !kIsWeb && Platform.isWindows;

  String get _resolvedApiOrigin => resolveHttpOrigin(
    Uri.tryParse(widget.apiBaseUrl),
    fallback: 'http://127.0.0.1:5000',
  );

  @override
  void initState() {
    super.initState();
    _urlController.text = widget.initialUrl;
    _urlFocus.addListener(() {
      if (mounted && _urlFocused != _urlFocus.hasFocus) {
        setState(() => _urlFocused = _urlFocus.hasFocus);
      }
    });
    unawaited(_init());
  }

  Future<void> _init() async {
    final initial = widget.initialUrl.trim();
    if (initial.isEmpty || initial == 'about:blank') {
      return;
    }
    if (_useWindowsWebView) {
      final ready = await _ensureWindowsWebView();
      if (ready && _winWebView != null) {
        await _winWebView!.loadUrl(initial);
        return;
      }
    }
    await _ensureServerSession();
    await _navigate(initial);
  }

  Future<bool> _ensureWindowsWebView() async {
    if (_winReady && _winWebView != null) return true;
    try {
      final ctrl = WebviewController();
      await ctrl.initialize();
      if (!mounted) return false;
      setState(() {
        _winWebView = ctrl;
        _winReady = true;
      });
      return true;
    } catch (_) {
      if (!mounted) return false;
      setState(
        () => _error = 'Embedded browser is unavailable on this device. Switching to server view.',
      );
      return false;
    }
  }

  Future<void> _ensureServerSession() async {
    if (_serverSessionId != null) return;
    final res = await http.post(
      Uri.parse('$_resolvedApiOrigin/api/browser/sessions'),
    );
    if (res.statusCode == 200) {
      final data = jsonDecode(res.body) as Map<String, dynamic>;
      _serverSessionId = data['sessionId'] as String?;
    }
  }

  Future<void> _navigate(String rawUrl) async {
    final trimmed = rawUrl.trim();
    if (trimmed.isEmpty || trimmed == 'about:blank') return;
    final url = trimmed.startsWith('http://') || trimmed.startsWith('https://')
        ? trimmed
        : 'https://$trimmed';
    _urlController.text = url;

    if (_useWindowsWebView) {
      final ready = await _ensureWindowsWebView();
      if (ready && _winWebView != null) {
        await _winWebView!.loadUrl(url);
        return;
      }
    }

    setState(() {
      _loading = true;
      _error = null;
    });
    try {
      await _ensureServerSession();
      final id = _serverSessionId;
      if (id == null) {
        setState(() {
          _error = 'Could not create server browser session.';
          _loading = false;
        });
        return;
      }
      final openRes = await http.post(
        Uri.parse('$_resolvedApiOrigin/api/browser/sessions/$id/open'),
        headers: const {'content-type': 'application/json'},
        body: jsonEncode({'url': url}),
      );
      if (openRes.statusCode != 200) {
        setState(() {
          _error = 'Navigation failed (${openRes.statusCode})';
          _loading = false;
        });
        return;
      }
      final snapRes = await http.get(
        Uri.parse('$_resolvedApiOrigin/api/browser/sessions/$id/snapshot'),
      );
      if (snapRes.statusCode == 200 && mounted) {
        final snap = jsonDecode(snapRes.body) as Map<String, dynamic>;
        final children = (snap['children'] as List<dynamic>? ?? const [])
            .whereType<Map<String, dynamic>>()
            .toList(growable: false);
        setState(() {
          _snapshotTitle = (snap['name'] as String?) ?? url;
          _snapshotLinks = children;
          _loading = false;
        });
      }
    } catch (e) {
      if (mounted) {
        setState(() {
          _error = '$e';
          _loading = false;
        });
      }
    }
  }

  @override
  void dispose() {
    _urlController.dispose();
    _urlFocus.dispose();
    _winWebView?.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final type = UiType.of(context);
    final isDark = Theme.of(context).brightness == Brightness.dark;
    final chromeSurface = isDark
        ? const Color(0xFF272729)
        : const Color(0xFFF5F5F7);
    final pillSurface = isDark
        ? const Color(0xFF1D1D1F)
        : const Color(0xFFFFFFFF);
    const actionBlue = Color(0xFF0066CC);
    final localTarget = _resolvedApiOrigin;
    final quickLinks = <(String, String)>[
      ('Linear', 'https://linear.app'),
      ('GitHub', 'https://github.com'),
      ('Local', localTarget),
    ];

    return ColoredBox(
      color: chromeSurface,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Container(
            padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
            decoration: BoxDecoration(
              color: chromeSurface,
              border: Border(bottom: BorderSide(color: c.borderHairline)),
            ),
            child: LayoutBuilder(
              builder: (context, constraints) {
                final isCompact = constraints.maxWidth < 520;
                final urlField = Container(
                  height: 36,
                  padding: const EdgeInsets.symmetric(horizontal: 14),
                  decoration: BoxDecoration(
                    color: pillSurface,
                    borderRadius: BorderRadius.circular(9999),
                    border: Border.all(
                      color: _urlFocused ? actionBlue : c.borderHairline,
                      width: _urlFocused ? 1.5 : 1,
                    ),
                  ),
                  child: Row(
                    children: [
                      Icon(
                        LucideIcons.globe,
                        size: 14,
                        color: _urlFocused ? actionBlue : c.textMuted,
                      ),
                      const SizedBox(width: 8),
                      Expanded(
                        child: TextField(
                          key: const ValueKey('ino-browser-url-field'),
                          controller: _urlController,
                          focusNode: _urlFocus,
                          style: type.meta.copyWith(color: c.textStrong),
                          decoration: InputDecoration(
                            isDense: true,
                            filled: false,
                            border: InputBorder.none,
                            enabledBorder: InputBorder.none,
                            focusedBorder: InputBorder.none,
                            contentPadding: EdgeInsets.zero,
                            hintText: 'Search or enter website…',
                            hintStyle: type.caption.copyWith(
                              color: c.textSubtle,
                            ),
                          ),
                          onSubmitted: (v) => unawaited(_navigate(v.trim())),
                        ),
                      ),
                    ],
                  ),
                );

                final actions = [
                  UiMixIconButton(
                    key: const ValueKey('ino-browser-go-btn'),
                    icon: LucideIcons.arrowRight,
                    tooltip: 'Open URL',
                    size: 32,
                    iconSize: 16,
                    onPressed: () =>
                        unawaited(_navigate(_urlController.text.trim())),
                  ),
                  UiMixIconButton(
                    key: const ValueKey('ino-browser-refresh-btn'),
                    icon: LucideIcons.refreshCw,
                    tooltip: 'Reload page',
                    size: 32,
                    iconSize: 15,
                    onPressed: () =>
                        unawaited(_navigate(_urlController.text.trim())),
                  ),
                  for (final (label, target) in quickLinks)
                    InkWell(
                      borderRadius: BorderRadius.circular(9999),
                      onTap: () => unawaited(_navigate(target)),
                      child: Container(
                        height: 28,
                        padding: const EdgeInsets.symmetric(horizontal: 12),
                        alignment: Alignment.center,
                        decoration: BoxDecoration(
                          color: _urlController.text == target
                              ? actionBlue
                              : pillSurface,
                          borderRadius: BorderRadius.circular(9999),
                          border: Border.all(
                            color: _urlController.text == target
                                ? actionBlue
                                : c.borderHairline,
                          ),
                        ),
                        child: Text(
                          label,
                          style: UiType.textStyle(
                            12,
                            weight: FontWeight.w500,
                            color: _urlController.text == target
                                ? Colors.white
                                : c.textBody,
                          ),
                        ),
                      ),
                    ),
                ];

                if (isCompact) {
                  return Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      Row(
                        children: [
                          Expanded(child: urlField),
                          const SizedBox(width: 6),
                          actions[0],
                          const SizedBox(width: 4),
                          actions[1],
                        ],
                      ),
                      const SizedBox(height: 6),
                      Wrap(
                        spacing: 6,
                        runSpacing: 4,
                        children: actions.sublist(2),
                      ),
                    ],
                  );
                }

                return Row(
                  children: [
                    Expanded(child: urlField),
                    const SizedBox(width: 8),
                    for (var i = 0; i < actions.length; i++) ...[
                      if (i > 0) const SizedBox(width: 6),
                      actions[i],
                    ],
                  ],
                );
              },
            ),
          ),
          if (_error != null)
            Padding(
              padding: const EdgeInsets.fromLTRB(14, 12, 14, 0),
              child: UiErrorBoundaryCard(
                key: const ValueKey('ino-browser-error-card'),
                title: 'Could not open this page',
                message: FriendlyErrorFormatter.format(
                  _error!,
                  action: 'load this page',
                ).summary,
                detail: _error,
                retryLabel: 'Try again',
                onRetry: () => unawaited(_navigate(_urlController.text.trim())),
              ),
            ),
          Expanded(
            child: _winReady && _winWebView != null
                ? Webview(_winWebView!)
                : _loading
                ? Center(
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        UiLottie(
                          asset: 'assets/lottie/loading_orbit.json',
                          width: 44,
                          height: 44,
                          fallbackIcon: 'globe',
                          fallbackColor: c.accent,
                        ),
                        const SizedBox(height: 10),
                        Text(
                          'Loading page…',
                          style: UiType.textStyle(13, color: c.textMuted),
                        ),
                      ],
                    ),
                  )
                : (_snapshotTitle.isEmpty && _snapshotLinks.isEmpty)
                ? Center(
                    child: Padding(
                      padding: const EdgeInsets.all(24),
                      child: Column(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          Container(
                            width: 52,
                            height: 52,
                            decoration: BoxDecoration(
                              color: c.surfaceSunk,
                              borderRadius: BorderRadius.circular(tokens.card),
                              border: Border.all(color: c.borderHairline),
                            ),
                            child: Icon(
                              LucideIcons.globe,
                              size: 24,
                              color: c.textMuted,
                            ),
                          ),
                          const SizedBox(height: 12),
                          Text(
                            'Ino Browser',
                            style: UiType.textStyle(
                              15,
                              weight: FontWeight.w600,
                              color: c.textStrong,
                            ),
                          ),
                          const SizedBox(height: 4),
                          Text(
                            'Enter a URL above or pick a quick destination to browse.',
                            textAlign: TextAlign.center,
                            style: UiType.textStyle(13, color: c.textMuted),
                          ),
                        ],
                      ),
                    ),
                  )
                : ListView(
                    padding: const EdgeInsets.all(16),
                    children: [
                      if (_snapshotTitle.isNotEmpty)
                        Padding(
                          padding: const EdgeInsets.only(bottom: 12),
                          child: Text(
                            _snapshotTitle,
                            style: UiType.textStyle(
                              15,
                              weight: FontWeight.w600,
                              color: c.textStrong,
                            ),
                          ),
                        ),
                      Container(
                        decoration: BoxDecoration(
                          color: c.surfaceCard,
                          borderRadius: BorderRadius.circular(tokens.card),
                          border: Border.all(color: c.borderHairline),
                        ),
                        child: Column(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            for (var i = 0; i < _snapshotLinks.length; i++) ...[
                              if (i > 0)
                                Container(height: 1, color: c.borderHairline),
                              _BrowserSnapshotRow(
                                name:
                                    (_snapshotLinks[i]['name'] as String?) ??
                                    '',
                                selector:
                                    (_snapshotLinks[i]['selector']
                                        as String?) ??
                                    '',
                                onTap: () {
                                  final href =
                                      _snapshotLinks[i]['selector'] as String?;
                                  if (href != null && href.startsWith('http')) {
                                    unawaited(_navigate(href));
                                  }
                                },
                              ),
                            ],
                          ],
                        ),
                      ),
                    ],
                  ),
          ),
        ],
      ),
    );
  }
}

class _BrowserSnapshotRow extends StatelessWidget {
  const _BrowserSnapshotRow({
    required this.name,
    required this.selector,
    required this.onTap,
  });

  final String name;
  final String selector;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final type = UiType.of(context);
    return InkWell(
      onTap: onTap,
      child: Padding(
        padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
        child: Row(
          children: [
            Icon(LucideIcons.link, size: 14, color: c.accent),
            const SizedBox(width: 10),
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                mainAxisSize: MainAxisSize.min,
                children: [
                  Text(
                    name.isEmpty ? selector : name,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      13,
                      weight: FontWeight.w500,
                      color: c.textStrong,
                    ),
                  ),
                  if (selector.isNotEmpty) ...[
                    const SizedBox(height: 2),
                    Text(
                      selector,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: type.meta,
                    ),
                  ],
                ],
              ),
            ),
            const SizedBox(width: 8),
            Icon(LucideIcons.arrowUpRight, size: 14, color: c.textSubtle),
          ],
        ),
      ),
    );
  }
}
