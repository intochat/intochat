part of 'sovereign_control_center_popover.dart';

extension _SovereignControlCenterSheets on _SovereignControlCenterPopoverState {
  List<Widget> _buildExpandedSheets(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final type = UiType.of(context);
    final snap = widget.controller.snapshot;
    return [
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
                              style: type.caption,
                            ),
                          ),
                        ),
                      UiMixField(
                        key: const ValueKey('sovereign-wifi-ssid-input'),
                        controller: _wifiSsidCtrl,
                        label: 'SSID',
                        placeholder: 'Network name',
                      ),
                      const SizedBox(height: 6),
                      UiMixField(
                        key: const ValueKey('sovereign-wifi-pass-input'),
                        controller: _wifiPassCtrl,
                        label: 'WPA3 Passphrase',
                        placeholder: 'Passphrase',
                      ),
                      const SizedBox(height: 6),
                      UiMixButton(
                        key: const ValueKey('sovereign-wifi-connect-submit'),
                        label: 'Connect WPA3',
                        preset: UiMixButtonStyle.primary,
                        size: IcControlSize.sm,
                        onPressed: () async {
                          final ssid = _wifiSsidCtrl.text.trim();
                          if (ssid.isEmpty) return;
                          await widget.controller.connectWifi(
                            ssid,
                            _wifiPassCtrl.text,
                          );
                          _wifiPassCtrl.clear();
                          if (mounted) _rebuild(() => _wifiExpanded = false);
                        },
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
                              style: type.metaStrong,
                            ),
                          ),
                          UiMixButton(
                            key: const ValueKey('sovereign-bt-power-off'),
                            label: 'Turn Off',
                            preset: UiMixButtonStyle.ghost,
                            size: IcControlSize.sm,
                            onPressed: () async {
                              _rebuild(() => _bluetoothPairingOpen = false);
                              await widget.controller.setBluetoothPowered(
                                false,
                              );
                            },
                          ),
                        ],
                      ),
                      const SizedBox(height: 6),
                      UiMixButton(
                        key: const ValueKey('sovereign-bt-pair-headset'),
                        label: 'Pair Sovereign Studio Headset',
                        preset: UiMixButtonStyle.soft,
                        size: IcControlSize.sm,
                        onPressed: () async {
                          await widget.controller.pairBluetoothDevice(
                            'AA:BB:CC:11:22:33',
                            'Sovereign Studio Headset',
                          );
                          if (mounted) {
                            _rebuild(() => _bluetoothPairingOpen = false);
                          }
                        },
                      ),
                    ],
                  ),
                ),
              ],
    ];
  }
}
