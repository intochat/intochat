part of 'sovereign_hardware_controller.dart';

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

enum ActiveMobileComputeTier {
  onDeviceEdge,
  homeRtxZeroCost,
  confidentialCloudMetered,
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
    this.cellularRadioTech,
    this.cellularSignalBars = 0,
    this.cellularDataConnected = false,
    this.airplaneMode = false,
    this.activeComputeTier = ActiveMobileComputeTier.onDeviceEdge,
    this.cameraCaptureActive = false,
    this.microphoneCaptureActive = false,
    this.biometricUnlockAvailableAfu = false,
    this.strongBoxLockdownActive = false,
  });

  static const unavailable = SovereignHardwareSnapshot(available: false);

  final bool available;
  final String bootMode;
  final String activeSlot;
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
  final String? cellularRadioTech;
  final int cellularSignalBars;
  final bool cellularDataConnected;
  final bool airplaneMode;
  final ActiveMobileComputeTier activeComputeTier;
  final bool cameraCaptureActive;
  final bool microphoneCaptureActive;
  final bool biometricUnlockAvailableAfu;
  final bool strongBoxLockdownActive;

  bool get isEphemeralAmnesic => bootMode == 'ephemeral';
  bool get isPortablePocketOs => bootMode == 'portable';
  bool get hasPrivacySensorActive =>
      cameraCaptureActive || microphoneCaptureActive;

  String get computeTierBadgeLabel => switch (activeComputeTier) {
    ActiveMobileComputeTier.onDeviceEdge => 'On-Device · \$0',
    ActiveMobileComputeTier.homeRtxZeroCost => 'Home RTX · \$0',
    ActiveMobileComputeTier.confidentialCloudMetered => 'Attested Cloud TEE',
  };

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
    String? cellularRadioTech,
    int? cellularSignalBars,
    bool? cellularDataConnected,
    bool? airplaneMode,
    ActiveMobileComputeTier? activeComputeTier,
    bool? cameraCaptureActive,
    bool? microphoneCaptureActive,
    bool? biometricUnlockAvailableAfu,
    bool? strongBoxLockdownActive,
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
      cellularRadioTech: cellularRadioTech ?? this.cellularRadioTech,
      cellularSignalBars: cellularSignalBars ?? this.cellularSignalBars,
      cellularDataConnected:
          cellularDataConnected ?? this.cellularDataConnected,
      airplaneMode: airplaneMode ?? this.airplaneMode,
      activeComputeTier: activeComputeTier ?? this.activeComputeTier,
      cameraCaptureActive: cameraCaptureActive ?? this.cameraCaptureActive,
      microphoneCaptureActive:
          microphoneCaptureActive ?? this.microphoneCaptureActive,
      biometricUnlockAvailableAfu:
          biometricUnlockAvailableAfu ?? this.biometricUnlockAvailableAfu,
      strongBoxLockdownActive:
          strongBoxLockdownActive ?? this.strongBoxLockdownActive,
    );
  }

  factory SovereignHardwareSnapshot.fromJson(Map<Object?, Object?> map) {
    final rawWifi = (map['wifiSsid'] as String?)?.trim();
    final rawBt = (map['connectedBluetoothAudio'] as String?)?.trim();
    final rawCell = (map['cellularRadioTech'] as String?)?.trim();
    final rawTier = (map['activeComputeTier'] as String?)?.trim();
    final tier = switch (rawTier) {
      'homeRtxZeroCost' => ActiveMobileComputeTier.homeRtxZeroCost,
      'confidentialCloudMetered' =>
        ActiveMobileComputeTier.confidentialCloudMetered,
      _ => ActiveMobileComputeTier.onDeviceEdge,
    };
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
      cellularRadioTech: (rawCell == null || rawCell.isEmpty) ? null : rawCell,
      cellularSignalBars: ((map['cellularSignalBars'] as num?)?.toInt() ?? 0)
          .clamp(0, 4),
      cellularDataConnected: map['cellularDataConnected'] == true,
      airplaneMode: map['airplaneMode'] == true,
      activeComputeTier: tier,
      cameraCaptureActive: map['cameraCaptureActive'] == true,
      microphoneCaptureActive: map['microphoneCaptureActive'] == true,
      biometricUnlockAvailableAfu: map['biometricUnlockAvailableAfu'] == true,
      strongBoxLockdownActive: map['strongBoxLockdownActive'] == true,
    );
  }
}

