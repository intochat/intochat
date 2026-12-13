import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

/// Compact Sovereign hardware status pill rendered inside `OsBar` ONLY when
/// [SovereignHardwareController.isAvailable] is `true` (renders `SizedBox.shrink()`
/// on Web, Windows, and macOS so existing layouts remain 100% unchanged — #935).
class SovereignHardwareTrayPill extends StatelessWidget {
  const SovereignHardwareTrayPill({
    super.key,
    required this.controller,
    required this.onTap,
    this.selected = false,
  });

  final SovereignHardwareController controller;
  final VoidCallback onTap;
  final bool selected;

  @override
  Widget build(BuildContext context) {
    return ListenableBuilder(
      listenable: controller,
      builder: (context, _) {
        final snap = controller.snapshot;
        if (!snap.available) {
          return const SizedBox.shrink();
        }
        final c = UiColors.of(context);
        final tokens = UiTokens.of(context);
        return Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            if (snap.isEphemeralAmnesic) ...[
              Container(
                key: const ValueKey('os-bar-amnesic-ram-badge'),
                height: 24,
                padding: const EdgeInsets.symmetric(horizontal: 8),
                alignment: Alignment.center,
                decoration: BoxDecoration(
                  color: Colors.amber.withValues(alpha: 0.16),
                  borderRadius: BorderRadius.circular(tokens.pill),
                  border: Border.all(
                    color: Colors.amber.withValues(alpha: 0.45),
                  ),
                ),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Icon(
                      LucideIcons.shieldAlert,
                      size: 12,
                      color: Colors.amber.shade700,
                    ),
                    const SizedBox(width: 4),
                    Text(
                      'AMNESIC RAM · USB-Yank Armed',
                      style: UiType.textStyle(
                        11.5,
                        weight: FontWeight.w700,
                        color: c.textStrong,
                      ),
                    ),
                  ],
                ),
              ),
              const SizedBox(width: 6),
            ] else if (snap.isPortablePocketOs) ...[
              Container(
                key: const ValueKey('os-bar-portable-pocket-badge'),
                height: 24,
                padding: const EdgeInsets.symmetric(horizontal: 8),
                alignment: Alignment.center,
                decoration: BoxDecoration(
                  color: c.accentTint,
                  borderRadius: BorderRadius.circular(tokens.pill),
                  border: Border.all(color: c.borderHairline),
                ),
                child: Text(
                  'PORTABLE POCKET OS',
                  style: UiType.textStyle(
                    11.5,
                    weight: FontWeight.w700,
                    color: c.accent,
                  ),
                ),
              ),
              const SizedBox(width: 6),
            ],
            Material(
              type: MaterialType.transparency,
              child: InkWell(
                key: const ValueKey('os-bar-sovereign-hardware'),
                borderRadius: BorderRadius.circular(tokens.xs),
                onTap: onTap,
                child: Container(
                  height: 30,
                  padding: const EdgeInsets.symmetric(horizontal: 8),
                  decoration: BoxDecoration(
                    color: selected ? c.accentTint : UiColors.transparent,
                    borderRadius: BorderRadius.circular(tokens.xs),
                  ),
                  child: Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      if (snap.hasPrivacySensorActive) ...[
                        Container(
                          key: const ValueKey('os-bar-privacy-sensor-dot'),
                          width: 8,
                          height: 8,
                          decoration: const BoxDecoration(
                            color: Colors.green,
                            shape: BoxShape.circle,
                          ),
                        ),
                        const SizedBox(width: 6),
                      ],
                      Icon(
                        snap.wifiSsid != null && snap.wifiSsid!.isNotEmpty
                            ? LucideIcons.wifi
                            : LucideIcons.wifiOff,
                        size: 13,
                        color: c.textBody,
                      ),
                      const SizedBox(width: 6),
                      Icon(
                        snap.muted || snap.volumePercent == 0
                            ? LucideIcons.volumeX
                            : LucideIcons.volume2,
                        size: 13,
                        color: c.textBody,
                      ),
                      if (snap.hasBattery && snap.batteryPercent != null) ...[
                        const SizedBox(width: 6),
                        Icon(
                          snap.isCharging || snap.onAcPower
                              ? LucideIcons.batteryCharging
                              : LucideIcons.battery,
                          size: 13,
                          color: c.textBody,
                        ),
                        const SizedBox(width: 3),
                        Text(
                          '${snap.batteryPercent}%',
                          style: UiType.textStyle(
                            11.5,
                            weight: FontWeight.w600,
                            color: c.textBody,
                            tnum: true,
                          ),
                        ),
                      ],
                      const SizedBox(width: 6),
                      Tooltip(
                        message: snap.gpuSleepingD3Cold
                            ? 'RTX dGPU sleeping (D3cold 0W)'
                            : 'Local GPU ready',
                        child: Container(
                          key: const ValueKey('os-bar-gpu-d3cold-dot'),
                          width: 7,
                          height: 7,
                          decoration: BoxDecoration(
                            color: snap.gpuSleepingD3Cold
                                ? Colors.teal.shade500
                                : Colors.amber.shade600,
                            shape: BoxShape.circle,
                          ),
                        ),
                      ),
                    ],
                  ),
                ),
              ),
            ),
          ],
        );
      },
    );
  }
}

/// Glass Sovereign System Control Center Popover (#935, #937):
/// Wi-Fi `iwd` WPA3 network selector, `PipeWire` audio volume & mute,
/// `/sys/class/backlight` screen brightness (`>= 5%`), Bluetooth headset/HID
/// pairing (`Discoverable = false` default), A/B slot & GPU status, Session Lock,
/// and Kernel UDS graceful Power Off / Reboot.
class SovereignControlCenterPopover extends StatefulWidget {
  const SovereignControlCenterPopover({
    super.key,
    required this.controller,
    required this.onClose,
    this.onOpenSettings,
  });

  final SovereignHardwareController controller;
  final VoidCallback onClose;
  final VoidCallback? onOpenSettings;

  @override
  State<SovereignControlCenterPopover> createState() =>
      _SovereignControlCenterPopoverState();
}

class _SovereignControlCenterPopoverState
    extends State<SovereignControlCenterPopover> {
  bool _confirmingPowerOff = false;
  bool _wifiExpanded = false;
  bool _bluetoothPairingOpen = false;
  final TextEditingController _wifiSsidCtrl = TextEditingController();
  final TextEditingController _wifiPassCtrl = TextEditingController();

  @override
  void dispose() {
    if (_bluetoothPairingOpen) {
      unawaited(widget.controller.setBluetoothPairingWindowOpen(false));
    }
    _wifiSsidCtrl.dispose();
    _wifiPassCtrl.dispose();
    super.dispose();
  }

  Future<void> _toggleBluetoothSheet() async {
    final next = !_bluetoothPairingOpen;
    setState(() => _bluetoothPairingOpen = next);
    await widget.controller.setBluetoothPairingWindowOpen(next);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return ListenableBuilder(
      listenable: widget.controller,
      builder: (context, _) {
        final snap = widget.controller.snapshot;
        return Padding(
          key: const ValueKey('sovereign-control-center-popover'),
          padding: const EdgeInsets.all(6),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Row(
                children: [
                  Icon(LucideIcons.cpu, size: 15, color: c.accent),
                  const SizedBox(width: 6),
                  Expanded(
                    child: Text(
                      'Sovereign OS · Slot ${snap.activeSlot} (${snap.bootMode})',
                      style: UiType.textStyle(
                        12.5,
                        weight: FontWeight.w700,
                        color: c.textStrong,
                      ),
                    ),
                  ),
                  Text(
                    snap.gpuSleepingD3Cold ? 'RTX D3cold (0W)' : 'GPU Active',
                    style: UiType.textStyle(11.5, color: c.textMuted),
                  ),
                ],
              ),
              const SizedBox(height: 10),
              // Wi-Fi + Bluetooth quick toggles
              Row(
                children: [
                  Expanded(
                    child: OutlinedButton.icon(
                      key: const ValueKey('sovereign-cc-wifi-button'),
                      icon: Icon(LucideIcons.wifi, size: 14, color: c.accent),
                      label: Text(
                        snap.wifiSsid ?? 'Join Wi-Fi',
                        overflow: TextOverflow.ellipsis,
                        style: UiType.textStyle(
                          11.5,
                          weight: FontWeight.w600,
                          color: c.textStrong,
                        ),
                      ),
                      onPressed: () {
                        setState(() => _wifiExpanded = !_wifiExpanded);
                        if (_wifiExpanded) {
                          unawaited(widget.controller.scanWifiNetworks());
                        }
                      },
                    ),
                  ),
                  const SizedBox(width: 8),
                  Expanded(
                    child: OutlinedButton.icon(
                      key: const ValueKey('sovereign-cc-bluetooth-button'),
                      icon: Icon(
                        LucideIcons.bluetooth,
                        size: 14,
                        color: snap.bluetoothPowered ? c.accent : c.textMuted,
                      ),
                      label: Text(
                        snap.connectedBluetoothAudio ??
                            (snap.bluetoothPowered
                                ? 'Bluetooth On'
                                : 'Bluetooth'),
                        overflow: TextOverflow.ellipsis,
                        style: UiType.textStyle(
                          11.5,
                          weight: FontWeight.w600,
                          color: c.textStrong,
                        ),
                      ),
                      onPressed: () async {
                        if (!snap.bluetoothPowered) {
                          await widget.controller.setBluetoothPowered(true);
                        }
                        await _toggleBluetoothSheet();
                      },
                    ),
                  ),
                ],
              ),
              if (_wifiExpanded) ...[
                const SizedBox(height: 8),
                Container(
                  key: const ValueKey('sovereign-cc-wifi-panel'),
                  padding: const EdgeInsets.all(8),
                  decoration: BoxDecoration(
                    color: c.surfaceCard,
                    borderRadius: BorderRadius.circular(tokens.sm),
                    border: Border.all(color: c.borderHairline),
                  ),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      for (final net in widget.controller.wifiNetworks)
                        InkWell(
                          key: ValueKey('sovereign-wifi-net-${net.ssid}'),
                          onTap: () => _wifiSsidCtrl.text = net.ssid,
                          child: Padding(
                            padding: const EdgeInsets.symmetric(vertical: 4),
                            child: Text(
                              '${net.ssid} (${net.security})',
                              style: UiType.textStyle(11.5, color: c.textBody),
                            ),
                          ),
                        ),
                      TextField(
                        key: const ValueKey('sovereign-wifi-ssid-input'),
                        controller: _wifiSsidCtrl,
                        decoration: const InputDecoration(
                          labelText: 'SSID',
                          isDense: true,
                        ),
                      ),
                      const SizedBox(height: 6),
                      TextField(
                        key: const ValueKey('sovereign-wifi-pass-input'),
                        controller: _wifiPassCtrl,
                        obscureText: true,
                        decoration: const InputDecoration(
                          labelText: 'WPA3 Passphrase',
                          isDense: true,
                        ),
                      ),
                      const SizedBox(height: 6),
                      FilledButton(
                        key: const ValueKey('sovereign-wifi-connect-submit'),
                        onPressed: () async {
                          final ssid = _wifiSsidCtrl.text.trim();
                          if (ssid.isEmpty) return;
                          await widget.controller.connectWifi(
                            ssid,
                            _wifiPassCtrl.text,
                          );
                          _wifiPassCtrl.clear();
                          if (mounted) setState(() => _wifiExpanded = false);
                        },
                        child: const Text('Connect WPA3'),
                      ),
                    ],
                  ),
                ),
              ],
              if (_bluetoothPairingOpen) ...[
                const SizedBox(height: 8),
                Container(
                  key: const ValueKey('sovereign-cc-bluetooth-panel'),
                  padding: const EdgeInsets.all(8),
                  decoration: BoxDecoration(
                    color: c.surfaceCard,
                    borderRadius: BorderRadius.circular(tokens.sm),
                    border: Border.all(color: c.borderHairline),
                  ),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      Row(
                        children: [
                          Expanded(
                            child: Text(
                              'Pairing active (PipeWire A2DP/HFP & HID)',
                              style: UiType.textStyle(
                                11.5,
                                weight: FontWeight.w600,
                                color: c.textStrong,
                              ),
                            ),
                          ),
                          TextButton(
                            key: const ValueKey('sovereign-bt-power-off'),
                            onPressed: () async {
                              setState(() => _bluetoothPairingOpen = false);
                              await widget.controller.setBluetoothPowered(
                                false,
                              );
                            },
                            child: const Text('Turn Off'),
                          ),
                        ],
                      ),
                      OutlinedButton(
                        key: const ValueKey('sovereign-bt-pair-headset'),
                        onPressed: () async {
                          await widget.controller.pairBluetoothDevice(
                            'AA:BB:CC:11:22:33',
                            'Sovereign Studio Headset',
                          );
                          if (mounted) {
                            setState(() => _bluetoothPairingOpen = false);
                          }
                        },
                        child: const Text('Pair Sovereign Studio Headset'),
                      ),
                    ],
                  ),
                ),
              ],
              const SizedBox(height: 10),
              // Screen Brightness Slider (clamped >= 5%)
              Row(
                children: [
                  Icon(LucideIcons.sun, size: 14, color: c.textBody),
                  Expanded(
                    child: Slider(
                      key: const ValueKey('sovereign-cc-brightness-slider'),
                      min: 5,
                      max: 100,
                      value: snap.brightnessPercent.clamp(5, 100).toDouble(),
                      onChanged: (v) =>
                          widget.controller.setBrightness(v.round()),
                    ),
                  ),
                  SizedBox(
                    width: 36,
                    child: Text(
                      '${snap.brightnessPercent}%',
                      textAlign: TextAlign.right,
                      style: UiType.textStyle(
                        11.5,
                        color: c.textMuted,
                        tnum: true,
                      ),
                    ),
                  ),
                ],
              ),
              // PipeWire Audio Volume Slider + Mute
              Row(
                children: [
                  IconButton(
                    key: const ValueKey('sovereign-cc-mute-toggle'),
                    iconSize: 15,
                    visualDensity: VisualDensity.compact,
                    icon: Icon(
                      snap.muted ? LucideIcons.volumeX : LucideIcons.volume2,
                      color: c.textBody,
                    ),
                    onPressed: () => widget.controller.setVolume(
                      snap.volumePercent,
                      muted: !snap.muted,
                    ),
                  ),
                  Expanded(
                    child: Slider(
                      key: const ValueKey('sovereign-cc-volume-slider'),
                      min: 0,
                      max: 100,
                      value: snap.volumePercent.clamp(0, 100).toDouble(),
                      onChanged: (v) =>
                          widget.controller.setVolume(v.round(), muted: false),
                    ),
                  ),
                  SizedBox(
                    width: 36,
                    child: Text(
                      '${snap.volumePercent}%',
                      textAlign: TextAlign.right,
                      style: UiType.textStyle(
                        11.5,
                        color: c.textMuted,
                        tnum: true,
                      ),
                    ),
                  ),
                ],
              ),
              const Divider(height: 14),
              if (_confirmingPowerOff)
                Wrap(
                  key: const ValueKey('sovereign-cc-power-confirm-row'),
                  alignment: WrapAlignment.end,
                  spacing: 6,
                  runSpacing: 6,
                  children: [
                    TextButton(
                      key: const ValueKey('sovereign-cc-power-cancel'),
                      style: TextButton.styleFrom(
                        visualDensity: VisualDensity.compact,
                      ),
                      onPressed: () =>
                          setState(() => _confirmingPowerOff = false),
                      child: const Text('Cancel'),
                    ),
                    FilledButton(
                      key: const ValueKey('sovereign-cc-poweroff-confirm'),
                      style: FilledButton.styleFrom(
                        visualDensity: VisualDensity.compact,
                      ),
                      onPressed: () async {
                        await widget.controller.requestPowerAction('poweroff');
                        widget.onClose();
                      },
                      child: const Text('Confirm Power Off'),
                    ),
                  ],
                )
              else
                Wrap(
                  alignment: WrapAlignment.spaceBetween,
                  crossAxisAlignment: WrapCrossAlignment.center,
                  spacing: 4,
                  runSpacing: 6,
                  children: [
                    TextButton.icon(
                      key: const ValueKey('sovereign-cc-lock-button'),
                      style: TextButton.styleFrom(
                        visualDensity: VisualDensity.compact,
                        padding: const EdgeInsets.symmetric(horizontal: 8),
                      ),
                      icon: const Icon(LucideIcons.lock, size: 13),
                      label: const Text('Lock'),
                      onPressed: () async {
                        widget.onClose();
                        await widget.controller.lockSession();
                      },
                    ),
                    TextButton.icon(
                      key: const ValueKey('sovereign-cc-lockdown-button'),
                      style: TextButton.styleFrom(
                        visualDensity: VisualDensity.compact,
                        padding: const EdgeInsets.symmetric(horizontal: 8),
                      ),
                      icon: const Icon(LucideIcons.shieldAlert, size: 13),
                      label: const Text('Lockdown (PIN)'),
                      onPressed: () async {
                        widget.onClose();
                        await widget.controller.engageLockdownRequirePin();
                      },
                    ),
                    TextButton.icon(
                      key: const ValueKey('sovereign-cc-reboot-button'),
                      style: TextButton.styleFrom(
                        visualDensity: VisualDensity.compact,
                        padding: const EdgeInsets.symmetric(horizontal: 8),
                      ),
                      icon: const Icon(LucideIcons.refreshCw, size: 13),
                      label: const Text('Reboot'),
                      onPressed: () async {
                        await widget.controller.requestPowerAction('reboot');
                        widget.onClose();
                      },
                    ),
                    FilledButton.tonalIcon(
                      key: const ValueKey('sovereign-cc-poweroff-button'),
                      style: FilledButton.styleFrom(
                        visualDensity: VisualDensity.compact,
                        padding: const EdgeInsets.symmetric(horizontal: 10),
                      ),
                      icon: const Icon(LucideIcons.power, size: 13),
                      label: const Text('Power Off'),
                      onPressed: () =>
                          setState(() => _confirmingPowerOff = true),
                    ),
                  ],
                ),
            ],
          ),
        );
      },
    );
  }
}
