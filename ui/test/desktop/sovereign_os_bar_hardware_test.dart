import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/desktop/bar/os_bar.dart';
import 'package:intochat_os_flutter_shell/desktop/bar/sovereign_control_center_popover.dart';
import 'package:intochat_os_flutter_shell/desktop/shell/compact_places.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/src/chat/picked_file_bytes.dart';

void main() {
  testWidgets(
    'OsBar hides Sovereign hardware tray when unavailable and renders Amnesic RAM badge, battery %, sliders, Wi-Fi WPA3, Bluetooth & Power Off over mock MethodChannel',
    (tester) async {
      await tester.binding.setSurfaceSize(const Size(1440, 900));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      const channel = MethodChannel('intochat.os/hardware', JSONMethodCodec());
      final calls = <MethodCall>[];
      tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(channel, (
        call,
      ) async {
        calls.add(call);
        switch (call.method) {
          case 'scanWifiNetworks':
            return [
              {
                'ssid': 'Sovereign-Mesh-5G',
                'rssi': -42,
                'security': 'WPA3-SAE',
              },
            ];
          case 'connectWifi':
          case 'setBrightness':
          case 'setAudioVolume':
          case 'setBluetoothPowered':
          case 'setBluetoothPairingWindowOpen':
          case 'pairBluetoothDevice':
          case 'requestPowerAction':
            return true;
          default:
            return null;
        }
      });
      addTearDown(
        () => tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(
          channel,
          null,
        ),
      );

      // 1. Unavailable on Web/Windows/macOS -> zero Sovereign widgets in OsBar
      final unavailableCtrl = SovereignHardwareController(
        channel: channel,
        initialSnapshot: SovereignHardwareSnapshot.unavailable,
      );
      addTearDown(unavailableCtrl.dispose);

      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.dark('fluent-acrylic'),
          home: Scaffold(body: OsBar(sovereignHardware: unavailableCtrl)),
        ),
      );
      expect(
        find.byKey(const ValueKey('os-bar-sovereign-hardware')),
        findsNothing,
      );

      // 2. Sovereign Ephemeral Amnesic RAM mode -> badge + battery + Control Center
      final hw = SovereignHardwareController(
        channel: channel,
        initialSnapshot: const SovereignHardwareSnapshot(
          available: true,
          bootMode: 'ephemeral',
          activeSlot: 'A',
          hasBattery: true,
          batteryPercent: 87,
          onAcPower: false,
          brightnessPercent: 75,
          volumePercent: 60,
          gpuSleepingD3Cold: true,
        ),
      );
      addTearDown(hw.dispose);

      var popoverOpen = false;
      await tester.pumpWidget(
        StatefulBuilder(
          builder: (context, setState) => MaterialApp(
            theme: UiTheme.dark('fluent-acrylic'),
            home: Scaffold(
              body: Column(
                children: [
                  OsBar(
                    sovereignHardware: hw,
                    sovereignHardwareOpen: popoverOpen,
                    onOpenSovereignHardware: () =>
                        setState(() => popoverOpen = !popoverOpen),
                  ),
                  if (popoverOpen)
                    SizedBox(
                      width: 360,
                      child: SovereignControlCenterPopover(
                        controller: hw,
                        onClose: () => setState(() => popoverOpen = false),
                      ),
                    ),
                ],
              ),
            ),
          ),
        ),
      );

      expect(
        find.byKey(const ValueKey('os-bar-amnesic-ram-badge')),
        findsOneWidget,
      );
      expect(find.text('87%'), findsOneWidget);

      // Open Control Center
      await tester.tap(find.byKey(const ValueKey('os-bar-sovereign-hardware')));
      await tester.pumpAndSettle();
      expect(
        find.byKey(const ValueKey('sovereign-control-center-popover')),
        findsOneWidget,
      );

      // Adjust brightness & mute toggle
      await tester.tap(find.byKey(const ValueKey('sovereign-cc-mute-toggle')));
      await tester.pump();
      expect(calls.any((c) => c.method == 'setAudioVolume'), isTrue);

      // Join WPA3 Wi-Fi
      await tester.tap(find.byKey(const ValueKey('sovereign-cc-wifi-button')));
      await tester.pumpAndSettle();
      expect(find.textContaining('Sovereign-Mesh-5G'), findsOneWidget);
      await tester.tap(
        find.byKey(const ValueKey('sovereign-wifi-net-Sovereign-Mesh-5G')),
      );
      await tester.enterText(
        find.byKey(const ValueKey('sovereign-wifi-pass-input')),
        'wpa3-sovereign-passphrase',
      );
      await tester.tap(
        find.byKey(const ValueKey('sovereign-wifi-connect-submit')),
      );
      await tester.pumpAndSettle();
      expect(hw.snapshot.wifiSsid, 'Sovereign-Mesh-5G');

      // Bluetooth pairing window toggles discoverable ONLY while open
      expect(hw.snapshot.bluetoothDiscoverable, isFalse);
      await tester.tap(
        find.byKey(const ValueKey('sovereign-cc-bluetooth-button')),
      );
      await tester.pumpAndSettle();
      expect(hw.snapshot.bluetoothPowered, isTrue);
      expect(hw.snapshot.bluetoothDiscoverable, isTrue);
      await tester.tap(find.byKey(const ValueKey('sovereign-bt-pair-headset')));
      await tester.pumpAndSettle();
      expect(hw.snapshot.bluetoothDiscoverable, isFalse);
      expect(hw.snapshot.connectedBluetoothAudio, 'Sovereign Studio Headset');

      // Power Off confirmation dispatches graceful Kernel drain over MethodChannel
      await tester.tap(
        find.byKey(const ValueKey('sovereign-cc-poweroff-button')),
      );
      await tester.pump();
      await tester.tap(
        find.byKey(const ValueKey('sovereign-cc-poweroff-confirm')),
      );
      await tester.pumpAndSettle();
      expect(
        calls.any(
          (c) =>
              c.method == 'requestPowerAction' &&
              (c.arguments as Map)['action'] == 'poweroff',
        ),
        isTrue,
      );
    },
  );

  testWidgets(
    'CompactYouPage exposes Sovereign hardware controls on ARM64 mobile and OsFilePicker uses internal Sovereign modal without OS dialogs',
    (tester) async {
      final hw = SovereignHardwareController(
        initialSnapshot: const SovereignHardwareSnapshot(
          available: true,
          bootMode: 'portable',
          activeSlot: 'B',
        ),
      );
      addTearDown(hw.dispose);

      OsFilePicker.debugForceSovereignMode = true;
      OsFilePicker.debugWorkspaceFilesLoader = () async => [
        PlatformFile(
          name: 'sovereign-plan.md',
          size: 18,
          bytes: Uint8List.fromList('Sovereign OS Notes'.codeUnits),
        ),
      ];
      addTearDown(() {
        OsFilePicker.debugForceSovereignMode = null;
        OsFilePicker.debugWorkspaceFilesLoader = null;
      });

      FilePickerResult? pickedResult;
      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.dark('fluent-acrylic'),
          home: Scaffold(
            body: Column(
              children: [
                Builder(
                  builder: (ctx) => ElevatedButton(
                    key: const ValueKey('test-open-sovereign-picker'),
                    onPressed: () async {
                      pickedResult = await OsFilePicker.pickFiles(ctx);
                    },
                    child: const Text('Pick File'),
                  ),
                ),
                Expanded(
                  child: CompactYouPage(
                    profileMenu: null,
                    sovereignHardware: hw,
                    onOpenSettings: () {},
                    onOpenTheme: () {},
                    onOpenApps: () {},
                    onOpenPalette: () {},
                    onOpenChat: () {},
                  ),
                ),
              ],
            ),
          ),
        ),
      );

      expect(
        find.byKey(const ValueKey('compact-you-sovereign-hardware-card')),
        findsOneWidget,
      );

      await tester.tap(
        find.byKey(const ValueKey('test-open-sovereign-picker')),
      );
      await tester.pumpAndSettle();
      expect(
        find.byKey(const ValueKey('sovereign-workspace-file-picker')),
        findsOneWidget,
      );
      await tester.tap(
        find.byKey(const ValueKey('sovereign-picker-item-sovereign-plan.md')),
      );
      await tester.pump();
      await tester.tap(find.byKey(const ValueKey('sovereign-picker-confirm')));
      await tester.pumpAndSettle();

      expect(pickedResult?.files.single.name, 'sovereign-plan.md');
    },
  );
}
