part of 'node_context.dart';

abstract final class IntentGate {
  static Map<String, dynamic>? check(
    IntentNode intent, {
    bool Function(String app)? knowsApp,
  }) {
    switch (intent.intentKind) {
      case IntentKind.copy:
        return {'kind': 'copy', 'text': intent.arg ?? ''};
      case IntentKind.openSettings:
        final page = intent.arg ?? '';
        if (page.isNotEmpty && !isValidIntentAppKey(page)) return null;
        return {
          'kind': 'os_uri',
          'uri': Uri(
            scheme: 'os',
            host: 'window',
            path: '/open',
            queryParameters: {
              'app': 'settings',
              'section': ?(page.isEmpty ? null : page),
            },
          ).toString(),
          'host': 'window',
        };
      case IntentKind.openWindow:
        final uri = Uri.tryParse(intent.arg ?? '');
        if (isWindowUri(uri, '/save-brain')) {
          return {'kind': 'save-brain'};
        }
        if (isWindowUri(uri, '/secure')) {
          final name = uri!.queryParameters['name'];
          final label = uri.queryParameters['label'];
          return {
            'kind': 'secret-vault',
            if (name != null && isValidSecretName(name)) 'name': name,
            'label': ?label,
          };
        }
        if (!isAllowedOpenWindowUri(uri)) {
          return null;
        }
        final app = uri!.queryParameters['app'] ?? '';
        if (!isValidIntentAppKey(app) || !(knowsApp?.call(app) ?? false)) {
          return null;
        }
        final input = uri.queryParameters['input'];
        final rebuilt = Uri(
          scheme: 'os',
          host: 'window',
          path: '/open',
          queryParameters: {'app': app, 'input': ?input},
        );
        return {
          'kind': 'os_uri',
          'uri': rebuilt.toString(),
          'host': 'window',
          'intent': intent.arg,
        };
    }
  }
}

String controlNameOf(String? automationName, String label, String key) =>
    automationName != null && automationName.isNotEmpty
    ? automationName
    : label.isNotEmpty
    ? label
    : key;
