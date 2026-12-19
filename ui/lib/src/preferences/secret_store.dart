import 'dart:io' show Platform;

import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

/// Runtime topology for Plane 4 client secret storage.
enum SecretStoreTopology {
  /// Standard desktop/mobile/web platform where `flutter_secure_storage` is safe.
  standard,

  /// Sovereign OS DRM embedded runner (`ui/drm`): no D-Bus `org.freedesktop.secrets` / `libsecret`.
  sovereignDrm,

  /// Halium mobile Linux embedder (`ui/halium`): no desktop keyring daemon.
  halium,
}

/// Delegate representing Kernel `SecretsEndpoints` / `PinVault` (`ICPV1`) custody.
abstract interface class KernelSecretsDelegate {
  Future<String?> read(String key);

  Future<void> write(String key, String value);

  Future<void> delete(String key);
}

/// Detects whether the current process runs on Sovereign DRM (`ui/drm`) or Halium (`ui/halium`),
/// where `flutter_secure_storage_linux` must NEVER be invoked.
SecretStoreTopology detectSecretStoreTopology({
  bool? isSovereignDrm,
  bool? isHalium,
  Map<String, String>? environment,
}) {
  if (isHalium == true) return SecretStoreTopology.halium;
  if (isSovereignDrm == true) return SecretStoreTopology.sovereignDrm;

  if (kIsWeb) return SecretStoreTopology.standard;

  final env = environment ?? Platform.environment;
  final topology = (env['INTOCHAT_UI_TOPOLOGY'] ?? env['INTOCHAT_TOPOLOGY'] ?? '')
      .trim()
      .toLowerCase();
  if (topology == 'halium' || env['INTOCHAT_HALIUM'] == '1') {
    return SecretStoreTopology.halium;
  }
  final sovereignDrm = (env['INTOCHAT_SOVEREIGN_DRM'] ?? '')
      .trim()
      .toLowerCase();
  if (topology == 'drm' ||
      topology == 'sovereign' ||
      topology == 'sovereign-drm' ||
      sovereignDrm == '1' ||
      sovereignDrm == 'true' ||
      sovereignDrm == 'yes' ||
      env['INTOCHAT_SOVEREIGN_BARE_METAL'] == '1' ||
      env['INTOCHAT_DRM'] == '1') {
    return SecretStoreTopology.sovereignDrm;
  }

  return SecretStoreTopology.standard;
}

/// Plane 4 client secret store wrapper around [FlutterSecureStorage].
///
/// Explicitly gates [FlutterSecureStorage] off `ui/drm` (Sovereign DRM) and
/// `ui/halium`, delegating to [KernelSecretsDelegate] (`SecretsEndpoints` /
/// `PinVault` `ICPV1`) on those topologies so `flutter_secure_storage_linux`
/// is never invoked without D-Bus `libsecret`.
final class SecretStore {
  SecretStore({
    SecretStoreTopology? topology,
    this.kernelDelegate,
    FlutterSecureStorage Function()? secureStorageFactory,
  }) : topology = topology ?? detectSecretStoreTopology(),
       _secureStorageFactory =
           secureStorageFactory ?? (() => const FlutterSecureStorage());

  final SecretStoreTopology topology;
  final KernelSecretsDelegate? kernelDelegate;
  final FlutterSecureStorage Function() _secureStorageFactory;
  FlutterSecureStorage? _secureStorage;

  /// True when `flutter_secure_storage` is bypassed in favor of Kernel custody.
  bool get usesKernelCustody =>
      topology == SecretStoreTopology.sovereignDrm ||
      topology == SecretStoreTopology.halium;

  FlutterSecureStorage _resolveSecureStorage() =>
      _secureStorage ??= _secureStorageFactory();

  KernelSecretsDelegate _requireKernelDelegate() {
    final delegate = kernelDelegate;
    if (delegate == null) {
      throw StateError(
        'SecretStore on ${topology.name} requires a KernelSecretsDelegate '
        '(SecretsEndpoints / PinVault ICPV1); flutter_secure_storage is disabled.',
      );
    }
    return delegate;
  }

  Future<String?> read(String key) {
    if (usesKernelCustody) {
      return _requireKernelDelegate().read(key);
    }
    return _resolveSecureStorage().read(key: key);
  }

  Future<void> write(String key, String value) {
    if (usesKernelCustody) {
      return _requireKernelDelegate().write(key, value);
    }
    return _resolveSecureStorage().write(key: key, value: value);
  }

  Future<void> delete(String key) {
    if (usesKernelCustody) {
      return _requireKernelDelegate().delete(key);
    }
    return _resolveSecureStorage().delete(key: key);
  }
}
