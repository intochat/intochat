import 'dart:io';

import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/src/preferences/local_preferences.dart';
import 'package:intochat_os_flutter_shell/src/preferences/secret_store.dart';
import 'package:intochat_os_flutter_shell/src/preferences/user_preferences.dart';
import 'package:intochat_os_flutter_shell/src/theme/tokens/ui_tokens.dart'
    show BarLayout, DesktopTone;
import 'package:intochat_os_flutter_shell/workspace/workspace_preferences_io.dart';
import 'package:shared_preferences/shared_preferences.dart';
import 'package:shared_preferences_platform_interface/shared_preferences_async_platform_interface.dart';
import 'package:shared_preferences_platform_interface/types.dart';

final class _FakeSharedPreferencesAsyncPlatform
    extends SharedPreferencesAsyncPlatform {
  final Map<String, Object> data = {};

  @override
  Future<void> clear(
    ClearPreferencesParameters parameters,
    SharedPreferencesOptions options,
  ) async {
    data.clear();
  }

  @override
  Future<bool?> getBool(String key, SharedPreferencesOptions options) async =>
      data[key] as bool?;

  @override
  Future<double?> getDouble(
    String key,
    SharedPreferencesOptions options,
  ) async => data[key] as double?;

  @override
  Future<int?> getInt(String key, SharedPreferencesOptions options) async =>
      data[key] as int?;

  @override
  Future<Set<String>> getKeys(
    GetPreferencesParameters parameters,
    SharedPreferencesOptions options,
  ) async => data.keys.toSet();

  @override
  Future<Map<String, Object>> getPreferences(
    GetPreferencesParameters parameters,
    SharedPreferencesOptions options,
  ) async => Map<String, Object>.from(data);

  @override
  Future<String?> getString(
    String key,
    SharedPreferencesOptions options,
  ) async => data[key] as String?;

  @override
  Future<List<String>?> getStringList(
    String key,
    SharedPreferencesOptions options,
  ) async => data[key] as List<String>?;

  @override
  Future<void> setBool(
    String key,
    bool value,
    SharedPreferencesOptions options,
  ) async {
    data[key] = value;
  }

  @override
  Future<void> setDouble(
    String key,
    double value,
    SharedPreferencesOptions options,
  ) async {
    data[key] = value;
  }

  @override
  Future<void> setInt(
    String key,
    int value,
    SharedPreferencesOptions options,
  ) async {
    data[key] = value;
  }

  @override
  Future<void> setString(
    String key,
    String value,
    SharedPreferencesOptions options,
  ) async {
    data[key] = value;
  }

  @override
  Future<void> setStringList(
    String key,
    List<String> value,
    SharedPreferencesOptions options,
  ) async {
    data[key] = value;
  }
}

final class _FakeKernelSecretsDelegate implements KernelSecretsDelegate {
  final Map<String, String> values = {};

  @override
  Future<String?> read(String key) async => values[key];

  @override
  Future<void> write(String key, String value) async {
    values[key] = value;
  }

  @override
  Future<void> delete(String key) async {
    values.remove(key);
  }
}

final class _FakeFlutterSecureStorage extends FlutterSecureStorage {
  _FakeFlutterSecureStorage();

  final Map<String, String> values = {};

  @override
  Future<String?> read({
    required String key,
    IOSOptions? iOptions,
    AndroidOptions? aOptions,
    LinuxOptions? lOptions,
    WebOptions? webOptions,
    MacOsOptions? mOptions,
    WindowsOptions? wOptions,
  }) async => values[key];

  @override
  Future<void> write({
    required String key,
    required String? value,
    IOSOptions? iOptions,
    AndroidOptions? aOptions,
    LinuxOptions? lOptions,
    WebOptions? webOptions,
    MacOsOptions? mOptions,
    WindowsOptions? wOptions,
  }) async {
    if (value == null) {
      values.remove(key);
    } else {
      values[key] = value;
    }
  }

  @override
  Future<void> delete({
    required String key,
    IOSOptions? iOptions,
    AndroidOptions? aOptions,
    LinuxOptions? lOptions,
    WebOptions? webOptions,
    MacOsOptions? mOptions,
    WindowsOptions? wOptions,
  }) async {
    values.remove(key);
  }
}

void main() {
  group('SharedPreferencesAsyncLocalPreferences & UserPreferencesStore', () {
    late _FakeSharedPreferencesAsyncPlatform fakePlatform;

    setUp(() {
      fakePlatform = _FakeSharedPreferencesAsyncPlatform();
      SharedPreferencesAsyncPlatform.instance = fakePlatform;
    });

    test(
      'persists and hydrates LocalPreferences via SharedPreferencesAsync',
      () async {
        final prefs = SharedPreferencesAsyncLocalPreferences(
          prefs: SharedPreferencesAsync(),
        );
        await prefs.write(PreferenceStore.localDensity, 'compact');
        await prefs.write(PreferenceStore.localReducedMotion, 'on');

        expect(prefs.read(PreferenceStore.localDensity), 'compact');

        final reloaded = SharedPreferencesAsyncLocalPreferences(
          prefs: SharedPreferencesAsync(),
        );
        await reloaded.load();
        expect(reloaded.read(PreferenceStore.localDensity), 'compact');
        expect(reloaded.read(PreferenceStore.localReducedMotion), 'on');
      },
    );

    test('UserPreferencesStore persists and hydrates Plane 3 fields', () async {
      final store = UserPreferencesStore(prefs: SharedPreferencesAsync());
      final altLayout = BarLayout.values.last;
      store.updateOptimistic(
        (cur) => cur.copyWith(
          density: 'spacious',
          barLayout: altLayout,
          desktopTone: DesktopTone.peat,
          motion: 'reduced',
        ),
      );
      await store.persistToDeviceStore();

      final hydrated = UserPreferencesStore(prefs: SharedPreferencesAsync());
      await hydrated.hydrateFromDeviceStore();
      expect(hydrated.value.density, 'spacious');
      expect(hydrated.value.barLayout, altLayout);
      expect(hydrated.value.desktopTone, DesktopTone.peat);
      expect(hydrated.value.motion, 'reduced');
    });
  });

  group('workspace_preferences_io (non-Windows & migration)', () {
    late Directory sandboxRoot;
    late Directory appSupportDir;
    late Directory legacyTempDir;

    setUp(() async {
      sandboxRoot = await Directory.systemTemp.createTemp(
        'intochat_prefs_test_',
      );
      appSupportDir = Directory('${sandboxRoot.path}/app_support');
      legacyTempDir = Directory('${sandboxRoot.path}/legacy_temp');
      await appSupportDir.create(recursive: true);
      await legacyTempDir.create(recursive: true);

      debugOverridePreferencesDirectoryProvider = () async => appSupportDir;
      debugOverrideLegacyTempDirectoryProvider = () => legacyTempDir;
      debugOverrideIsMacOsOrLinux = true;
    });

    tearDown(() async {
      debugOverridePreferencesDirectoryProvider = null;
      debugOverrideLegacyTempDirectoryProvider = null;
      debugOverrideIsMacOsOrLinux = null;
      if (await sandboxRoot.exists()) {
        await sandboxRoot.delete(recursive: true);
      }
    });

    test('resolves under getApplicationSupportDirectory and never Directory.systemTemp', () async {
      final dir = await resolvePreferencesDirectory();
      expect(dir.path, startsWith(appSupportDir.path));
      expect(dir.path, isNot(startsWith(legacyTempDir.path)));

      await writePreferences('workspace.state', '{"density":"compact"}');
      expect(await readPreferences('workspace.state'), '{"density":"compact"}');
    });

    test(
      'migrates legacy systemTemp file once non-destructively on macOS/Linux',
      () async {
        final legacyPrefsDir = Directory(
          '${legacyTempDir.path}/IntoChat.OS/preferences',
        );
        await legacyPrefsDir.create(recursive: true);
        debugOverridePreferencesDirectoryProvider = () async => legacyTempDir;
        await writePreferences('legacy.key', '{"tone":"sand"}');
        debugOverridePreferencesDirectoryProvider = () async => appSupportDir;

        final migrated = await readPreferences('legacy.key');
        expect(migrated, '{"tone":"sand"}');

        final primaryFiles = await (await resolvePreferencesDirectory())
            .list()
            .toList();
        expect(primaryFiles, isNotEmpty);
        final legacyFiles = await legacyPrefsDir.list().toList();
        expect(legacyFiles, isNotEmpty);
      },
    );
  });

  group('SecretStore topology guard', () {
    test('bypasses flutter_secure_storage on ui/drm (sovereignDrm)', () async {
      var secureStorageConstructed = false;
      final kernel = _FakeKernelSecretsDelegate();

      final store = SecretStore(
        topology: SecretStoreTopology.sovereignDrm,
        kernelDelegate: kernel,
        secureStorageFactory: () {
          secureStorageConstructed = true;
          return _FakeFlutterSecureStorage();
        },
      );

      expect(store.usesKernelCustody, isTrue);
      await store.write('api.token', 'pinvault://abc');
      expect(await store.read('api.token'), 'pinvault://abc');
      await store.delete('api.token');
      expect(await store.read('api.token'), isNull);
      expect(secureStorageConstructed, isFalse);
    });

    test('bypasses flutter_secure_storage on ui/halium', () async {
      var secureStorageConstructed = false;
      final kernel = _FakeKernelSecretsDelegate();

      final store = SecretStore(
        topology: SecretStoreTopology.halium,
        kernelDelegate: kernel,
        secureStorageFactory: () {
          secureStorageConstructed = true;
          return _FakeFlutterSecureStorage();
        },
      );

      expect(store.usesKernelCustody, isTrue);
      await store.write('session.key', 'icpv1-sealed');
      expect(await store.read('session.key'), 'icpv1-sealed');
      expect(secureStorageConstructed, isFalse);
    });

    test(
      'uses FlutterSecureStorage on standard desktop/mobile topology',
      () async {
        final fakeStorage = _FakeFlutterSecureStorage();
        final store = SecretStore(
          topology: SecretStoreTopology.standard,
          secureStorageFactory: () => fakeStorage,
        );

        expect(store.usesKernelCustody, isFalse);
        await store.write('oauth.refresh', 'tok-123');
        expect(await store.read('oauth.refresh'), 'tok-123');
        await store.delete('oauth.refresh');
        expect(await store.read('oauth.refresh'), isNull);
      },
    );

    test('detectSecretStoreTopology recognizes DRM and Halium env vars', () {
      expect(
        detectSecretStoreTopology(environment: {'INTOCHAT_UI_TOPOLOGY': 'drm'}),
        SecretStoreTopology.sovereignDrm,
      );
      expect(
        detectSecretStoreTopology(
          environment: {'INTOCHAT_UI_TOPOLOGY': 'halium'},
        ),
        SecretStoreTopology.halium,
      );
      expect(
        detectSecretStoreTopology(environment: const {}),
        SecretStoreTopology.standard,
      );
    });
  });
}
