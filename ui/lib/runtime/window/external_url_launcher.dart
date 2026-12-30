import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:flutter/services.dart';

import 'package:intochat_os_flutter_shell/runtime/window/desktop_window_service.dart';
import 'package:intochat_os_flutter_shell/runtime/window/external_url_launcher_io.dart'
    if (dart.library.js_interop) 'package:intochat_os_flutter_shell/runtime/window/external_url_launcher_web.dart';

const String kIntoChatDocsUrl = 'https://intochat.ai/docs';
const String kIntoChatIssuesUrl = 'https://github.com/intochat/intochat/issues';

/// Returns true only for well-formed `https://` URLs with a non-empty host.
/// Rejects local/executable schemes (`file:`, `javascript:`, `http:`, etc.).
bool isSafeHttpsUrl(String raw) {
  final trimmed = raw.trim();
  if (trimmed.isEmpty) return false;
  final uri = Uri.tryParse(trimmed);
  if (uri == null || !uri.hasScheme) return false;
  return uri.scheme.toLowerCase() == 'https' && uri.host.trim().isNotEmpty;
}

/// Opens a validated `https://` URL in the platform browser (or a new tab on
/// web). If launching the browser fails for a valid `https://` URL, copies the
/// URL to the clipboard as a fallback and returns `false`.
Future<bool> openExternalUrlWithFallback(
  String rawUrl,
  DesktopWindowService windows, {
  Future<void> Function(String text)? copyFallback,
}) async {
  final trimmed = rawUrl.trim();
  if (!isSafeHttpsUrl(trimmed)) return false;

  final launched = kIsWeb
      ? openBrowserUrlWeb(trimmed)
      : await windows.openExternalUrl(trimmed);
  if (launched) return true;

  if (copyFallback != null) {
    await copyFallback(trimmed);
  } else {
    try {
      await Clipboard.setData(ClipboardData(text: trimmed));
    } catch (_) {
      // Ignore clipboard failures in headless/restricted environments.
    }
  }
  return false;
}
