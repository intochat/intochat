import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/workspace/known_apps.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  final known = knownAppsFor(const ['tasks', 'files']);
  Map<String, dynamic>? open(String arg) => IntentGate.check(
    IntentNode(intentKind: IntentKind.openWindow, arg: arg),
    knowsApp: known.contains,
  );

  test('an OpenWindow intent opens only an app the shell knows', () {
    expect(
      open('os://window/open?app=tasks')?['uri'],
      'os://window/open?app=tasks',
    );
    expect(open('os://window/open?app=files'), isNotNull);
    expect(open('os://window/open?app=unknown-app'), isNull);
    expect(open('https://example.test/'), isNull);
  });

  test('a folded app opens by id though the launcher does not list it', () {
    final gate = knowsAppIn(known);
    Map<String, dynamic>? openFolded(String arg) => IntentGate.check(
      IntentNode(intentKind: IntentKind.openWindow, arg: arg),
      knowsApp: gate,
    );

    expect(known.contains('usage'), isFalse);
    expect(
      openFolded('os://window/open?app=usage')?['uri'],
      'os://window/open?app=usage',
    );
    expect(openFolded('os://window/open?app=tasks'), isNotNull);
    expect(openFolded('os://window/open?app=unknown-app'), isNull);
  });

  test('the session admits a folded app without listing it as installed', () {
    final session = BrainSessionController(
      brainId: 'local',
      installedApps: const ['tasks'],
    );
    expect(session.knowsApp('usage'), isTrue);
    expect(session.installedApps.contains('usage'), isFalse);
    expect(session.knowsApp('unknown-app'), isFalse);
    session.dispose();
  });

  test('P3.2: browser and standalone craft studios are unhidden while developer tools stay hidden', () {
    expect(compiledOsAppIds.contains('browser'), isTrue);
    expect(isDeveloperOrOnDemandApp('figcraft'), isFalse);
    expect(isDeveloperOrOnDemandApp('gridcraft'), isFalse);
    expect(isDeveloperOrOnDemandApp('photocraft'), isFalse);
    expect(isDeveloperOrOnDemandApp('creator'), isFalse);
    expect(isDeveloperOrOnDemandApp('browser'), isFalse);
    expect(isDeveloperOrOnDemandApp('devui'), isTrue);
    expect(isDeveloperOrOnDemandApp('aspire'), isTrue);
    expect(isDeveloperOrOnDemandApp('installer'), isTrue);
  });

  test('W1-C: dynamic Vibe app IDs from backend manifest and screen.dynamic pass intent gate', () {
    final dynamicKnown = knownAppsFor(const ['tasks', 'vibe-calc']);
    final gate = knowsAppIn(dynamicKnown);

    expect(compiledOsAppIds.contains('vibe-calc'), isFalse);
    expect(gate('vibe-calc'), isTrue);
    expect(gate('screen.dynamic/vibe-timer'), isTrue);
    expect(gate('dynamic:vibe-notes'), isTrue);
    expect(isDynamicScreenAppId('screen.dynamic/vibe-timer'), isTrue);
    expect(isDynamicScreenAppId('unknown-app'), isFalse);
    expect(gate('unknown-app'), isFalse);
  });

  test(
    'W2-B: ServerAppManifest drives known IDs, hidden flag, and calm surface',
    () {
      final manifest = ServerAppManifest.fromJson({
        'schemaVersion': 1,
        'brainId': 'local',
        'apps': [
          {
            'id': 'vibe-budget',
            'title': 'Budget Tracker',
            'kind': 'dynamic',
            'category': 'Workspace',
            'capabilities': ['dynamic-screen', 'windowed'],
            'hidden': false,
          },
          {
            'id': 'internal-probe',
            'title': 'Probe',
            'kind': 'installed',
            'category': 'System',
            'capabilities': ['inspect'],
            'hidden': true,
          },
        ],
      });

      final merged = knownAppsFor(const ['tasks'], manifest: manifest);
      final gate = knowsAppIn(merged);

      expect(manifest.schemaVersion, 1);
      expect(manifest.brainId, 'local');
      expect(gate('vibe-budget'), isTrue);
      expect(gate('tasks'), isTrue);
      expect(
        isDeveloperOrOnDemandApp('internal-probe', manifest: manifest),
        isTrue,
      );
      expect(
        isDeveloperOrOnDemandApp('vibe-budget', manifest: manifest),
        isFalse,
      );
      expect(calmSurfaceForApp('internal-probe', manifest: manifest), 'System');
      expect(calmSurfaceForApp('vibe-budget', manifest: manifest), 'Workspace');
    },
  );
}
