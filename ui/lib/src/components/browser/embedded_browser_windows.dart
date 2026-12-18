import 'dart:async';
import 'dart:io';
import 'dart:math';

import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:webview_windows/webview_windows.dart';

import '../../design/artcraft_web_url.dart' show resolveHttpOrigin;
import 'embedded_browser_drm.dart';

// One native environment per process. User-facing embedded web apps (Muncly CRM, Orleans, Relate, DevUI)
// use a persistent brain-scoped userDataPath WITHOUT `--remote-debugging-port` so persisted cookies and
// logins are never exposed over an unauthenticated localhost CDP socket.

Future<int>? _environment;
typedef EnvironmentFactory = Future<int> Function();

@visibleForTesting
EnvironmentFactory environmentFactory = _defaultEnvironmentFactory;

@visibleForTesting
bool? debugBrowserPlatformSupported;

String _resolvePersistentProfilePath() {
  final rawBrain = IntoChatOSUiClient.activeClient?.defaultBrainId ?? 'default';
  final safeBrain = rawBrain.replaceAll(RegExp(r'[^a-zA-Z0-9_-]'), '_');
  final appData = Platform.environment['LOCALAPPDATA'];
  if (appData != null && appData.trim().isNotEmpty) {
    final dir = Directory(
      '$appData${Platform.pathSeparator}IntoChatOS${Platform.pathSeparator}webview2${Platform.pathSeparator}$safeBrain',
    );
    dir.createSync(recursive: true);
    return dir.path;
  }
  return Directory.systemTemp.createTempSync('intochat-os-browser-').path;
}

Future<int> _defaultEnvironmentFactory() async {
  final userDataPath = _resolvePersistentProfilePath();
  try {
    await WebviewController.initializeEnvironment(
      userDataPath: userDataPath,
      additionalArguments:
          '--disable-background-networking '
          '--disable-features=ServiceWorker '
          '--force-webrtc-ip-handling-policy=disable_non_proxied_udp',
    );
  } on PlatformException catch (e) {
    if (e.code != 'environment_already_initialized') rethrow;
  }
  return 0;
}

bool _isAllowedDirectBrowserUri(String raw) {
  final trimmed = raw.trim();
  if (trimmed.isEmpty) return false;
  final uri = Uri.tryParse(trimmed);
  return uri != null &&
      uri.hasAuthority &&
      uri.host.isNotEmpty &&
      (uri.scheme == 'http' || uri.scheme == 'https');
}

/// Pure, app-agnostic URL resolver for Windows WebView2.
/// Resolves any root-relative Kernel route (e.g. `/orleans`, `/aspire`,
/// `/widgetbook`, `/devui/`, `/artcraft/{id}/index.html`) against the host
/// environment's resolved UI base, or the active authenticated
/// [IntoChatOSUiClient]'s origin. Rejects non-HTTP(S) schemes (`file://`,
/// `javascript:`, `data:`, `unix://`) and empty hosts by returning `''`.
///
/// When the resolved URL shares the same origin as the active authenticated
/// [IntoChatOSUiClient], exchanges the shell session for a one-time launch
/// ticket via `POST /auth/webview-ticket` so the WebView receives a valid
/// session cookie via `/auth/webview-enter?ticket=...`, falling back
/// gracefully to the direct URL if the endpoint is unavailable.
String _resolveAllowedOrigin() {
  final uiBase = IntoChatOSHostEnv.resolveUiBaseRaw();
  final parsedUiBase = uiBase.isNotEmpty
      ? Uri.tryParse(uiBase)
      : IntoChatOSUiClient.activeClient?.baseUri;
  return resolveHttpOrigin(parsedUiBase, fallback: '');
}

@visibleForTesting
WebviewPermissionDecision resolveWebviewPermissionDecision(
  String url,
  WebviewPermissionKind kind,
  bool isUserInitiated, {
  String? allowedOrigin,
}) {
  // webview_windows 0.4.0 maps newer WebView2 permission kinds such as
  // COREWEBVIEW2_PERMISSION_KIND_FILE_READ_WRITE to WebviewPermissionKind.unknown.
  if (kind != WebviewPermissionKind.clipboardRead &&
      kind != WebviewPermissionKind.unknown) {
    return WebviewPermissionDecision.deny;
  }

  final uri = Uri.tryParse(url.trim());
  if (uri == null ||
      !uri.hasAuthority ||
      uri.host.isEmpty ||
      (uri.scheme != 'http' && uri.scheme != 'https')) {
    return WebviewPermissionDecision.deny;
  }

  final path = uri.path.toLowerCase();
  if (path != '/artcraft' && !path.startsWith('/artcraft/')) {
    return WebviewPermissionDecision.deny;
  }

  final expectedOrigin = allowedOrigin ?? _resolveAllowedOrigin();
  if (expectedOrigin.isEmpty) {
    return WebviewPermissionDecision.deny;
  }

  final requestOrigin = resolveHttpOrigin(uri, fallback: '');
  return requestOrigin == expectedOrigin
      ? WebviewPermissionDecision.allow
      : WebviewPermissionDecision.deny;
}

Future<String> _resolveDirectUrl(String rawUri) async {
  final trimmed = rawUri.trim();
  if (trimmed.isEmpty) return '';

  final client = IntoChatOSUiClient.activeClient;
  String resolved = trimmed;
  final isRootRelative = trimmed.startsWith('/') && !trimmed.startsWith('//');
  if (isRootRelative) {
    final uiBase = IntoChatOSHostEnv.resolveUiBaseRaw();
    final parsedUiBase = uiBase.isNotEmpty
        ? Uri.tryParse(uiBase)
        : client?.baseUri;
    final origin = resolveHttpOrigin(parsedUiBase, fallback: '');
    if (origin.isEmpty) return '';
    resolved = '$origin$trimmed';
  }

  if (!_isAllowedDirectBrowserUri(resolved)) {
    return '';
  }

  if (client == null) return resolved;

  final clientOrigin = resolveHttpOrigin(client.baseUri, fallback: '');
  final targetUri = Uri.tryParse(resolved);
  if (clientOrigin.isEmpty ||
      targetUri == null ||
      resolveHttpOrigin(targetUri, fallback: '') != clientOrigin) {
    return resolved;
  }

  final path = targetUri.path.isEmpty ? '/' : targetUri.path;
  final targetPath = targetUri.hasQuery ? '$path?${targetUri.query}' : path;
  final enterUrl = await client.mintWebViewTicket(targetPath);
  if (enterUrl == null) return resolved;

  final fragmentSuffix = targetUri.hasFragment ? '#${targetUri.fragment}' : '';
  return '$clientOrigin$enterUrl$fragmentSuffix';
}

class EmbeddedBrowser extends StatefulWidget {
  const EmbeddedBrowser({
    super.key,
    this.uri = '',
    required this.onConnect,
    required this.onDisconnect,
    this.onUnavailable,
  });
  final String uri;
  final Future<void> Function(int, String)? onConnect;
  final Future<void> Function(String)? onDisconnect;
  final Future<void> Function(String)? onUnavailable;

  @override
  State<EmbeddedBrowser> createState() => _EmbeddedBrowserState();
}

class _EmbeddedBrowserState extends State<EmbeddedBrowser> {
  WebviewController? _controller;
  final String _session = List.generate(
    16,
    (_) => Random.secure().nextInt(256).toRadixString(16).padLeft(2, '0'),
  ).join();
  String? _error;
  bool _ready = false;
  bool _connected = false;
  bool _controllerDisposed = false;
  bool get _supported =>
      debugBrowserPlatformSupported ??
      (Platform.isWindows && defaultTargetPlatform == TargetPlatform.windows);

  bool get _useSovereignDrmWpe =>
      Platform.isLinux && IntoChatOSHostEnv.isSovereignBareMetal();

  static const String _blockedUriMessage =
      'Choose an HTTP or HTTPS page to display.';

  @override
  void initState() {
    super.initState();
    if (!_useSovereignDrmWpe && _supported) {
      final trimmed = widget.uri.trim();
      final isRootRelative =
          trimmed.startsWith('/') && !trimmed.startsWith('//');
      if (widget.onConnect == null &&
          !isRootRelative &&
          !_isAllowedDirectBrowserUri(trimmed)) {
        _error = _blockedUriMessage;
        return;
      }
      unawaited(_initialize());
    }
  }

  @override
  void didUpdateWidget(EmbeddedBrowser oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (widget.onConnect == null && widget.uri != oldWidget.uri) {
      final requestedUri = widget.uri;
      if (requestedUri.trim().isEmpty) {
        if (mounted) {
          setState(() => _error = _blockedUriMessage);
        }
        return;
      }
      unawaited(
        _resolveDirectUrl(requestedUri).then((resolved) async {
          if (!mounted || _controllerDisposed || widget.uri != requestedUri) {
            return;
          }
          if (!_isAllowedDirectBrowserUri(resolved)) {
            setState(() => _error = _blockedUriMessage);
            return;
          }
          if (_error != null) {
            setState(() => _error = null);
          }
          final controller = _controller;
          if (_ready && controller != null) {
            await controller.loadUrl(resolved);
          } else if (controller == null) {
            await _initialize();
          }
        }),
      );
    }
  }

  Future<void> _initialize() async {
    try {
      String? initialDirectUrl;
      if (widget.onConnect == null) {
        initialDirectUrl = widget.uri.trim().isEmpty
            ? ''
            : await _resolveDirectUrl(widget.uri);
        if (!mounted) return;
        if (!_isAllowedDirectBrowserUri(initialDirectUrl)) {
          setState(() => _error = _blockedUriMessage);
          return;
        }
      }

      final port = await (_environment ??= environmentFactory());
      if (!mounted) return;
      final controller = WebviewController();
      _controller = controller;
      await controller.initialize();
      if (!mounted) {
        await _disposeController();
        return;
      }
      await controller.setPopupWindowPolicy(WebviewPopupWindowPolicy.deny);
      final initialUrl = widget.onConnect == null
          ? initialDirectUrl!
          : 'about:blank#intochat-os-$_session';
      await controller.loadUrl(initialUrl);
      if (!mounted) return;
      setState(() => _ready = true);
      if (port > 0) {
        _connected = true;
        await widget.onConnect?.call(port, _session);
        if (!mounted) await widget.onDisconnect?.call(_session);
      }
    } catch (error) {
      _environment = null;
      final message =
          'Browser could not start. Check the WebView2 runtime and restart this window.\n$error';
      if (mounted) setState(() => _error = message);
      await widget.onUnavailable?.call(message);
    }
  }

  @override
  void dispose() {
    if (_connected) unawaited(_disconnect());
    unawaited(_disposeController());
    super.dispose();
  }

  Future<void> _disposeController() async {
    final controller = _controller;
    if (!_controllerDisposed &&
        controller != null &&
        controller.value.isInitialized) {
      _controllerDisposed = true;
      await controller.dispose();
    }
  }

  Future<void> _disconnect() async {
    try {
      await widget.onDisconnect?.call(_session);
    } catch (_) {
      /* The native page is also closed below. */
    }
  }

  @override
  Widget build(BuildContext context) {
    if (_useSovereignDrmWpe) {
      return SovereignJailedWpeBrowser(
        uri: widget.uri,
        onConnect: widget.onConnect,
        onDisconnect: widget.onDisconnect,
        onUnavailable: widget.onUnavailable,
      );
    }
    if (!_supported) {
      return const Center(
        child: Text('Browsing requires the Windows desktop app.'),
      );
    }
    if (_error != null) {
      return Center(child: SelectionArea(child: Text(_error!)));
    }
    if (!_ready) return const Center(child: CircularProgressIndicator());
    return Webview(
      _controller!,
      permissionRequested: (url, kind, isUserInitiated) =>
          resolveWebviewPermissionDecision(url, kind, isUserInitiated),
    );
  }
}
