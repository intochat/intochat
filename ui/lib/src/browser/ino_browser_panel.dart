import 'dart:async';
import 'dart:convert';
import 'dart:io' show Platform;

import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:http/http.dart' as http;
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:webview_windows/webview_windows.dart';

import '../theme/colors/ui_colors.dart';

/// Built-in IntoChat browser panel for Ino & the user.
/// Uses native WebView2 on Windows desktop (no X-Frame-Options blocks for Linear/GitHub/Gmail)
/// and falls back to the server-side `IBrowserSession` API on Web/other platforms.
class InoBrowserPanel extends StatefulWidget {
  const InoBrowserPanel({
    super.key,
    required this.apiBaseUrl,
    this.initialUrl = 'https://linear.app',
  });

  final String apiBaseUrl;
  final String initialUrl;

  @override
  State<InoBrowserPanel> createState() => _InoBrowserPanelState();
}

class _InoBrowserPanelState extends State<InoBrowserPanel> {
  final TextEditingController _urlController = TextEditingController();
  WebviewController? _winWebView;
  bool _winReady = false;
  String? _serverSessionId;
  String _snapshotTitle = '';
  List<Map<String, dynamic>> _snapshotLinks = const [];
  bool _loading = false;
  String? _error;

  bool get _useWindowsWebView => !kIsWeb && Platform.isWindows;

  @override
  void initState() {
    super.initState();
    _urlController.text = widget.initialUrl;
    unawaited(_init());
  }

  Future<void> _init() async {
    if (_useWindowsWebView) {
      try {
        final ctrl = WebviewController();
        await ctrl.initialize();
        await ctrl.loadUrl(widget.initialUrl);
        if (!mounted) return;
        setState(() {
          _winWebView = ctrl;
          _winReady = true;
        });
        return;
      } catch (e) {
        if (!mounted) return;
        setState(() => _error = 'WebView2 init failed, using server session: $e');
      }
    }
    await _ensureServerSession();
    await _navigate(widget.initialUrl);
  }

  Future<void> _ensureServerSession() async {
    if (_serverSessionId != null) return;
    final res = await http.post(Uri.parse('${widget.apiBaseUrl}/api/browser/sessions'));
    if (res.statusCode == 200) {
      final data = jsonDecode(res.body) as Map<String, dynamic>;
      _serverSessionId = data['sessionId'] as String?;
    }
  }

  Future<void> _navigate(String rawUrl) async {
    final url = rawUrl.startsWith('http://') || rawUrl.startsWith('https://')
        ? rawUrl
        : 'https://$rawUrl';
    _urlController.text = url;

    if (_winReady && _winWebView != null) {
      await _winWebView!.loadUrl(url);
      return;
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
        Uri.parse('${widget.apiBaseUrl}/api/browser/sessions/$id/open'),
        headers: {'content-type': 'application/json'},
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
        Uri.parse('${widget.apiBaseUrl}/api/browser/sessions/$id/snapshot'),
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
    _winWebView?.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Column(
      children: [
        Container(
          padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
          decoration: BoxDecoration(
            color: c.surface,
            border: Border(bottom: BorderSide(color: c.hairline)),
          ),
          child: Row(
            children: [
              Icon(LucideIcons.globe, size: 16, color: c.accent),
              const SizedBox(width: 8),
              Expanded(
                child: TextField(
                  controller: _urlController,
                  style: TextStyle(color: c.strong, fontSize: 13),
                  decoration: InputDecoration(
                    isDense: true,
                    contentPadding:
                        const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
                    filled: true,
                    fillColor: c.elevated,
                    border: OutlineInputBorder(
                      borderRadius: BorderRadius.circular(8),
                      borderSide: BorderSide(color: c.hairline),
                    ),
                  ),
                  onSubmitted: (v) => unawaited(_navigate(v.trim())),
                ),
              ),
              const SizedBox(width: 8),
              IconButton(
                tooltip: 'Go',
                icon: Icon(LucideIcons.arrowRight, size: 16, color: c.accent),
                onPressed: () => unawaited(_navigate(_urlController.text.trim())),
              ),
              const SizedBox(width: 4),
              for (final (label, target) in const [
                ('Linear', 'https://linear.app'),
                ('GitHub', 'https://github.com'),
                ('Local', 'http://127.0.0.1:5000'),
              ])
                Padding(
                  padding: const EdgeInsets.only(left: 4),
                  child: ActionChip(
                    label: Text(label, style: TextStyle(color: c.strong, fontSize: 11.5)),
                    backgroundColor: c.elevated,
                    side: BorderSide(color: c.hairline),
                    visualDensity: VisualDensity.compact,
                    onPressed: () => unawaited(_navigate(target)),
                  ),
                ),
            ],
          ),
        ),
        if (_error != null)
          Container(
            width: double.infinity,
            padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 6),
            color: c.error.withValues(alpha: 0.14),
            child: Text(_error!, style: TextStyle(color: c.error, fontSize: 12)),
          ),
        Expanded(
          child: _winReady && _winWebView != null
              ? Webview(_winWebView!)
              : _loading
                  ? const Center(child: CircularProgressIndicator())
                  : ListView(
                      padding: const EdgeInsets.all(14),
                      children: [
                        if (_snapshotTitle.isNotEmpty)
                          Padding(
                            padding: const EdgeInsets.only(bottom: 10),
                            child: Text(
                              _snapshotTitle,
                              style: TextStyle(
                                color: c.strong,
                                fontSize: 15,
                                fontWeight: FontWeight.w600,
                              ),
                            ),
                          ),
                        for (final link in _snapshotLinks)
                          ListTile(
                            dense: true,
                            leading: Icon(LucideIcons.link,
                                size: 14, color: c.accent),
                            title: Text(
                              (link['name'] as String?) ?? '',
                              style: TextStyle(color: c.strong, fontSize: 13),
                            ),
                            subtitle: Text(
                              (link['selector'] as String?) ?? '',
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                              style: TextStyle(color: c.muted, fontSize: 11),
                            ),
                            onTap: () {
                              final href = link['selector'] as String?;
                              if (href != null && href.startsWith('http')) {
                                unawaited(_navigate(href));
                              }
                            },
                          ),
                      ],
                    ),
        ),
      ],
    );
  }
}
