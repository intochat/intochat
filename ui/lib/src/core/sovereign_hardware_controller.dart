import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter/services.dart';

import 'host_environment.dart';

@immutable
class SovereignWifiNetwork {
  const SovereignWifiNetwork({
    required this.ssid,
    this.rssiDbm = -55,
    this.security = 'WPA3-SAE',
  });

  final String ssid;
  final int rssiDbm;
  final String security;
}

@immutable
class SovereignHardwareSnapshot {
  const SovereignHardwareSnapshot({
    required this.available,
    this.bootMode = 'installed',
    this.activeSlot = 'A',
    this.batteryPercent,
    this.hasBattery = false,
    this.onAcPower = true,
    this.isCharging = false,
    this.brightnessPercent = 80,
    this.volumePercent = 70,
    this.muted = false,
    this.wifiSsid,
    this.bluetoothPowered = false,
    this.bluetoothDiscoverable = false,
    this.connectedBluetoothAudio,
    this.gpuSleepingD3Cold = false,
  });

  static const unavailable = SovereignHardwareSnapshot(available: false);

  final bool available;
  final String bootMode; // ephemeral | portable | installed | installer
  final String activeSlot; // A | B
  final int? batteryPercent;
  final bool hasBattery;
  final bool onAcPower;
  final bool isCharging;
  final int brightnessPercent;
  final int volumePercent;
  final bool muted;
  final String? wifiSsid;
  final bool bluetoothPowered;
  final bool bluetoothDiscoverable;
  final String? connectedBluetoothAudio;
  final bool gpuSleepingD3Cold;

  bool get isEphemeralAmnesic => bootMode == 'ephemeral';
  bool get isPortablePocketOs => bootMode == 'portable';

  SovereignHardwareSnapshot copyWith({
    bool? available,
    String? bootMode,
    String? activeSlot,
    int? batteryPercent,
    bool? hasBattery,
    bool? onAcPower,
    bool? isCharging,
    int? brightnessPercent,
    int? volumePercent,
    bool? muted,
    String? wifiSsid,
    bool? bluetoothPowered,
    bool? bluetoothDiscoverable,
    String? connectedBluetoothAudio,
    bool? gpuSleepingD3Cold,
  }) {
    return SovereignHardwareSnapshot(
      available: available ?? this.available,
      bootMode: bootMode ?? this.bootMode,
      activeSlot: activeSlot ?? this.activeSlot,
      batteryPercent: batteryPercent ?? this.batteryPercent,
      hasBattery: hasBattery ?? this.hasBattery,
      onAcPower: onAcPower ?? this.onAcPower,
      isCharging: isCharging ?? this.isCharging,
      brightnessPercent: brightnessPercent ?? this.brightnessPercent,
      volumePercent: volumePercent ?? this.volumePercent,
      muted: muted ?? this.muted,
      wifiSsid: wifiSsid ?? this.wifiSsid,
      bluetoothPowered: bluetoothPowered ?? this.bluetoothPowered,
      bluetoothDiscoverable:
          bluetoothDiscoverable ?? this.bluetoothDiscoverable,
      connectedBluetoothAudio:
          connectedBluetoothAudio ?? this.connectedBluetoothAudio,
      gpuSleepingD3Cold: gpuSleepingD3Cold ?? this.gpuSleepingD3Cold,
    );
  }

  factory SovereignHardwareSnapshot.fromJson(Map<Object?, Object?> map) {
    final rawWifi = (map['wifiSsid'] as String?)?.trim();
    final rawBt = (map['connectedBluetoothAudio'] as String?)?.trim();
    return SovereignHardwareSnapshot(
      available: map['available'] == true,
      bootMode: (map['bootMode'] as String?) ?? 'installed',
      activeSlot: (map['activeSlot'] as String?) ?? 'A',
      batteryPercent: (map['batteryPercent'] as num?)?.toInt(),
      hasBattery: map['hasBattery'] == true,
      onAcPower: map['onAcPower'] != false,
      isCharging: map['isCharging'] == true,
      brightnessPercent: ((map['brightnessPercent'] as num?)?.toInt() ?? 80)
          .clamp(5, 100),
      volumePercent: ((map['volumePercent'] as num?)?.toInt() ?? 70).clamp(
        0,
        100,
      ),
      muted: map['muted'] == true,
      wifiSsid: (rawWifi == null || rawWifi.isEmpty) ? null : rawWifi,
      bluetoothPowered: map['bluetoothPowered'] == true,
      bluetoothDiscoverable: map['bluetoothDiscoverable'] == true,
      connectedBluetoothAudio: (rawBt == null || rawBt.isEmpty) ? null : rawBt,
      gpuSleepingD3Cold: map['gpuSleepingD3Cold'] == true,
    );
  }
}

typedef SovereignUnlockVerifier = Future<bool> Function(
  String pinOrFidoAssertion,
);

/// Live controller bridging `intochat.os/hardware` (Wi-Fi `iwd`, `PipeWire` audio,
/// `/sys/class/backlight`, battery/AC, NVIDIA RTX `D3cold` status, Bluetooth,
/// `SW_LID` / idle screen lock, and Kernel UDS graceful power-off/reboot — #935, #937, #939).
class SovereignHardwareController extends ChangeNotifier {
  SovereignHardwareController({
    MethodChannel? channel,
    SovereignHardwareSnapshot? initialSnapshot,
    this.unlockVerifier,
    this.idleLockTimeout = const Duration(minutes: 15),
  }) : _channel =
           channel ??
           const MethodChannel('intochat.os/hardware', JSONMethodCodec()),
       _snapshot = initialSnapshot ?? SovereignHardwareSnapshot.unavailable {
    _channel.setMethodCallHandler(_handleInboundPlatformCall);
  }

  static SovereignHardwareController? _globalInstance;

  static SovereignHardwareController get instance =>
      _globalInstance ??= SovereignHardwareController();

  @visibleForTesting
  static set debugInstance(SovereignHardwareController? controller) {
    _globalInstance = controller;
  }

  final MethodChannel _channel;
  SovereignUnlockVerifier? unlockVerifier;
  Duration idleLockTimeout;

  SovereignHardwareSnapshot _snapshot;
  List<SovereignWifiNetwork> _wifiNetworks = const [];
  bool _isLocked = false;
  int _failedUnlockAttempts = 0;
  String? _lockFeedback;
  Timer? _idleTimer;

  SovereignHardwareSnapshot get snapshot => _snapshot;
  bool get isAvailable => _snapshot.available;
  List<SovereignWifiNetwork> get wifiNetworks => _wifiNetworks;
  bool get isLocked => _isLocked;
  int get failedUnlockAttempts => _failedUnlockAttempts;
  String? get lockFeedback => _lockFeedback;

  Future<void> initializeIfSovereign({bool forceProbe = false}) async {
    if (!forceProbe && !IntoChatOSHostEnv.isSovereignBareMetal()) {
      return;
    }
    await refreshSnapshot();
    _resetIdleTimer();
  }

  Future<void> refreshSnapshot() async {
    try {
      final raw = await _channel.invokeMethod<Object?>('getHardwareSnapshot');
      if (raw is Map<Object?, Object?>) {
        _snapshot = SovereignHardwareSnapshot.fromJson(raw);
        notifyListeners();
      }
    } catch (_) {
      // Remain unavailable on non-Sovereign platforms (Web/Windows/macOS).
    }
  }

  void recordUserActivity() {
    if (!isAvailable || _isLocked) return;
    _resetIdleTimer();
  }

  void _resetIdleTimer() {
    _idleTimer?.cancel();
    if (!isAvailable || idleLockTimeout <= Duration.zero) return;
    _idleTimer = Timer(idleLockTimeout, lockSession);
  }

  Future<void> lockSession() async {
    if (_isLocked) return;
    _idleTimer?.cancel();
    _isLocked = true;
    _lockFeedback = null;
    notifyListeners();
    unawaited(
      _channel.invokeMethod<Object?>('clearClipboard').catchError((_) => null),
    );
  }

  Future<bool> attemptUnlock(String pinOrFidoToken) async {
    final trimmed = pinOrFidoToken.trim();
    if (trimmed.isEmpty) {
      _lockFeedback = 'Enter your Owner PIN or touch your FIDO2 security key.';
      notifyListeners();
      return false;
    }

    bool verified = false;
    if (unlockVerifier != null) {
      verified = await unlockVerifier!(trimmed);
    } else {
      try {
        final res = await _channel.invokeMethod<Object?>('verifyUnlock', {
          'credential': trimmed,
        });
        verified = res == true;
      } catch (_) {
        verified = false;
      }
    }

    if (!verified) {
      _failedUnlockAttempts++;
      _lockFeedback =
          'Invalid PIN or FIDO2 assertion (attempt $_failedUnlockAttempts).';
      notifyListeners();
      return false;
    }

    _isLocked = false;
    _failedUnlockAttempts = 0;
    _lockFeedback = null;
    _resetIdleTimer();
    notifyListeners();
    return true;
  }

  Future<void> setBrightness(int percent) async {
    final clamped = percent.clamp(5, 100);
    _snapshot = _snapshot.copyWith(brightnessPercent: clamped);
    notifyListeners();
    try {
      await _channel.invokeMethod<Object?>('setBrightness', {
        'percent': clamped,
      });
    } catch (_) {}
  }

  Future<void> setVolume(int percent, {bool? muted}) async {
    final clamped = percent.clamp(0, 100);
    final nextMuted = muted ?? _snapshot.muted;
    _snapshot = _snapshot.copyWith(volumePercent: clamped, muted: nextMuted);
    notifyListeners();
    try {
      await _channel.invokeMethod<Object?>('setAudioVolume', {
        'percent': clamped,
        'muted': nextMuted,
      });
    } catch (_) {}
  }

  Future<void> scanWifiNetworks() async {
    try {
      final res = await _channel.invokeMethod<Object?>('scanWifiNetworks');
      if (res is List) {
        _wifiNetworks = [
          for (final item in res)
            if (item is Map<Object?, Object?> && item['ssid'] is String)
              SovereignWifiNetwork(
                ssid: item['ssid'] as String,
                rssiDbm: (item['rssi'] as num?)?.toInt() ?? -50,
                security: (item['security'] as String?) ?? 'WPA3-SAE',
              ),
        ];
        notifyListeners();
      }
    } catch (_) {}
  }

  Future<bool> connectWifi(String ssid, String passphrase) async {
    try {
      final ok = await _channel.invokeMethod<Object?>('connectWifi', {
        'ssid': ssid,
        'passphrase': passphrase,
      });
      if (ok == true) {
        _snapshot = _snapshot.copyWith(wifiSsid: ssid);
        notifyListeners();
        return true;
      }
    } catch (_) {}
    return false;
  }

  Future<void> setBluetoothPowered(bool powered) async {
    _snapshot = _snapshot.copyWith(
      bluetoothPowered: powered,
      bluetoothDiscoverable: false,
      connectedBluetoothAudio: powered ? _snapshot.connectedBluetoothAudio : '',
    );
    notifyListeners();
    try {
      await _channel.invokeMethod<Object?>('setBluetoothPowered', {
        'powered': powered,
      });
    } catch (_) {}
  }

  Future<void> setBluetoothPairingWindowOpen(bool open) async {
    _snapshot = _snapshot.copyWith(
      bluetoothDiscoverable: _snapshot.bluetoothPowered && open,
    );
    notifyListeners();
    try {
      await _channel.invokeMethod<Object?>('setBluetoothPairingWindowOpen', {
        'open': open,
      });
    } catch (_) {}
  }

  Future<void> pairBluetoothDevice(String mac, String name) async {
    _snapshot = _snapshot.copyWith(
      connectedBluetoothAudio: name,
      bluetoothDiscoverable: false,
    );
    notifyListeners();
    try {
      await _channel.invokeMethod<Object?>('pairBluetoothDevice', {
        'mac': mac,
        'name': name,
      });
    } catch (_) {}
  }

  Future<bool> requestPowerAction(String action) async {
    try {
      final ok = await _channel.invokeMethod<Object?>('requestPowerAction', {
        'action': action,
      });
      return ok == true;
    } catch (_) {
      return false;
    }
  }

  Future<Object?> _handleInboundPlatformCall(MethodCall call) async {
    if (call.method == 'onSessionLockRequested' ||
        call.method == 'onLidClosed') {
      await lockSession();
      return true;
    }
    if (call.method == 'onHardwareSnapshotChanged' &&
        call.arguments is Map<Object?, Object?>) {
      _snapshot = SovereignHardwareSnapshot.fromJson(
        call.arguments as Map<Object?, Object?>,
      );
      notifyListeners();
      return true;
    }
    return null;
  }

  @override
  void dispose() {
    _idleTimer?.cancel();
    super.dispose();
  }
}
