import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

part 'sovereign_hardware_tray_pill.dart';
part 'sovereign_control_center_sheets.dart';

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

  void _rebuild(VoidCallback fn) => setState(fn);

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final type = UiType.of(context);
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
                      style: type.metaStrong.copyWith(
                        fontWeight: FontWeight.w700,
                      ),
                    ),
                  ),
                  UiStatusChip(
                    status: snap.gpuSleepingD3Cold
                        ? IcStatusKind.done
                        : IcStatusKind.working,
                    label: snap.gpuSleepingD3Cold
                        ? 'RTX D3cold (0W)'
                        : 'GPU Active',
                  ),
                ],
              ),
              const SizedBox(height: 10),
              Row(
                children: [
                  Expanded(
                    child: UiMixButton(
                      key: const ValueKey('sovereign-cc-wifi-button'),
                      leading: Icon(
                        LucideIcons.wifi,
                        size: 14,
                        color: c.accent,
                      ),
                      label: snap.wifiSsid ?? 'Join Wi-Fi',
                      preset: _wifiExpanded
                          ? UiMixButtonStyle.soft
                          : UiMixButtonStyle.ghost,
                      size: IcControlSize.sm,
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
                    child: UiMixButton(
                      key: const ValueKey('sovereign-cc-bluetooth-button'),
                      leading: Icon(
                        LucideIcons.bluetooth,
                        size: 14,
                        color: snap.bluetoothPowered ? c.accent : c.textMuted,
                      ),
                      label:
                          snap.connectedBluetoothAudio ??
                          (snap.bluetoothPowered
                              ? 'Bluetooth On'
                              : 'Bluetooth'),
                      preset: snap.bluetoothPowered
                          ? UiMixButtonStyle.soft
                          : UiMixButtonStyle.ghost,
                      size: IcControlSize.sm,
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
              ..._buildExpandedSheets(context),
              const SizedBox(height: 10),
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
                      style: type.meta,
                    ),
                  ),
                ],
              ),
              Row(
                children: [
                  UiMixIconButton(
                    key: const ValueKey('sovereign-cc-mute-toggle'),
                    icon: snap.muted
                        ? LucideIcons.volumeX
                        : LucideIcons.volume2,
                    tooltip: snap.muted ? 'Unmute' : 'Mute',
                    size: 32,
                    iconSize: 15,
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
                      style: type.meta,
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
                    UiMixButton(
                      key: const ValueKey('sovereign-cc-power-cancel'),
                      label: 'Cancel',
                      preset: UiMixButtonStyle.ghost,
                      size: IcControlSize.sm,
                      onPressed: () =>
                          setState(() => _confirmingPowerOff = false),
                    ),
                    UiMixButton(
                      key: const ValueKey('sovereign-cc-poweroff-confirm'),
                      label: 'Confirm Power Off',
                      preset: UiMixButtonStyle.danger,
                      size: IcControlSize.sm,
                      onPressed: () async {
                        await widget.controller.requestPowerAction('poweroff');
                        widget.onClose();
                      },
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
                    UiMixButton(
                      key: const ValueKey('sovereign-cc-lock-button'),
                      leading: const Icon(LucideIcons.lock, size: 13),
                      label: 'Lock',
                      preset: UiMixButtonStyle.ghost,
                      size: IcControlSize.sm,
                      onPressed: () async {
                        widget.onClose();
                        await widget.controller.lockSession();
                      },
                    ),
                    UiMixButton(
                      key: const ValueKey('sovereign-cc-lockdown-button'),
                      leading: const Icon(LucideIcons.shieldAlert, size: 13),
                      label: 'Lockdown (PIN)',
                      preset: UiMixButtonStyle.ghost,
                      size: IcControlSize.sm,
                      onPressed: () async {
                        widget.onClose();
                        await widget.controller.engageLockdownRequirePin();
                      },
                    ),
                    UiMixButton(
                      key: const ValueKey('sovereign-cc-reboot-button'),
                      leading: const Icon(LucideIcons.refreshCw, size: 13),
                      label: 'Reboot',
                      preset: UiMixButtonStyle.ghost,
                      size: IcControlSize.sm,
                      onPressed: () async {
                        await widget.controller.requestPowerAction('reboot');
                        widget.onClose();
                      },
                    ),
                    UiMixButton(
                      key: const ValueKey('sovereign-cc-poweroff-button'),
                      leading: const Icon(LucideIcons.power, size: 13),
                      label: 'Power Off',
                      preset: UiMixButtonStyle.soft,
                      size: IcControlSize.sm,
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
