import 'dart:async';
import 'dart:convert';
import 'dart:io' show Platform;

import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:http/http.dart' as http;
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:webview_windows/webview_windows.dart';

import '../../src/core/friendly_error_formatter.dart';
import '../../src/design/artcraft_web_url.dart';
import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';

part 'ino_browser_panel_views.dart';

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
    if (initial.isEmpty || initial == 'about:blank') return;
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
        () => _error =
            'Embedded browser is unavailable on this device. Switching to server view.',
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
    await _navigateViaServer(url);
  }

  Future<void> _navigateViaServer(String url) async {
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
      await _fetchSnapshot(id, url);
    } catch (e) {
      if (mounted) {
        setState(() {
          _error = '$e';
          _loading = false;
        });
      }
    }
  }

  Future<void> _fetchSnapshot(String sessionId, String url) async {
    final snapRes = await http.get(
      Uri.parse('$_resolvedApiOrigin/api/browser/sessions/$sessionId/snapshot'),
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
    return ColoredBox(
      color: c.chrome,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          _buildToolbar(c, type),
          if (_error != null) _buildErrorBanner(),
          Expanded(child: _buildBody(c, tokens)),
        ],
      ),
    );
  }
}
