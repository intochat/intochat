import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/src/components/browser/embedded_browser_windows.dart';
import 'package:webview_windows/webview_windows.dart';

void main() {
  const origin = 'http://localhost:12166';

  group('resolveWebviewPermissionDecision', () {
    test('allows fileReadWrite (unknown) and clipboardRead for same-origin /artcraft/*', () {
      expect(
        resolveWebviewPermissionDecision(
          '$origin/artcraft/figcraft/index.html?doc=/work/ui.fig',
          WebviewPermissionKind.unknown,
          true,
          allowedOrigin: origin,
        ),
        WebviewPermissionDecision.allow,
      );
      expect(
        resolveWebviewPermissionDecision(
          '$origin/artcraft/figcraft',
          WebviewPermissionKind.clipboardRead,
          true,
          allowedOrigin: origin,
        ),
        WebviewPermissionDecision.allow,
      );
    });

    test('denies cross-origin /artcraft/* requests', () {
      expect(
        resolveWebviewPermissionDecision(
          'https://evil.example/artcraft/figcraft/index.html',
          WebviewPermissionKind.unknown,
          true,
          allowedOrigin: origin,
        ),
        WebviewPermissionDecision.deny,
      );
    });

    test('denies same-origin non-artcraft paths', () {
      expect(
        resolveWebviewPermissionDecision(
          '$origin/orleans',
          WebviewPermissionKind.unknown,
          true,
          allowedOrigin: origin,
        ),
        WebviewPermissionDecision.deny,
      );
    });

    test('denies other permission kinds even on same-origin /artcraft/*', () {
      expect(
        resolveWebviewPermissionDecision(
          '$origin/artcraft/figcraft/index.html',
          WebviewPermissionKind.camera,
          true,
          allowedOrigin: origin,
        ),
        WebviewPermissionDecision.deny,
      );
    });
  });
}
