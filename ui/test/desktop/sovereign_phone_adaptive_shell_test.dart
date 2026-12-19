import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:intochat_os_flutter_shell/desktop/bar/sovereign_control_center_popover.dart';
import 'package:intochat_os_flutter_shell/desktop/security/sovereign_lock_overlay.dart';
import 'package:intochat_os_flutter_shell/desktop/shell/compact_places.dart';
import 'package:intochat_os_flutter_shell/desktop/shell/desktop_adaptive_shell.dart';
import 'package:intochat_os_flutter_shell/desktop/bar/desktop_overlays.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/workspace/compute_usage_panel.dart';

void main() {
  testWidgets(
    'DesktopAdaptiveShell renders 360x800 & 390x844 Phone OS 5G, privacy dot, and 3-tier compute pill without overflow',
    (tester) async {
      const ch = MethodChannel(
        'intochat.os/hardware.phone_test',
        JSONMethodCodec(),
      );
      TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
          .setMockMethodCallHandler(ch, (_) async => true);
      addTearDown(
        () => TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
            .setMockMethodCallHandler(ch, null),
      );
      final hw = SovereignHardwareController(
        channel: ch,
        idleLockTimeout: Duration.zero,
        initialSnapshot: const SovereignHardwareSnapshot(
          available: true,
          bootMode: 'installed',
          activeSlot: 'A',
          hasBattery: true,
          batteryPercent: 84,
          onAcPower: false,
          wifiSsid: 'IntoChat-Home-WPA3',
          cellularRadioTech: '5G NR',
          cellularSignalBars: 4,
          cellularDataConnected: true,
          airplaneMode: false,
          activeComputeTier: ActiveMobileComputeTier.onDeviceEdge,
          cameraCaptureActive: true,
          biometricUnlockAvailableAfu: true,
        ),
      );
      addTearDown(hw.dispose);

      for (final size in const [Size(360, 800), Size(390, 844)]) {
        tester.view.physicalSize = size;
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        await tester.pumpWidget(
          MaterialApp(
            home: UiSeedThemeScope(
              seeds: UiThemeSeeds.warmPaper,
              child: Scaffold(
                body: DesktopAdaptiveShell(
                  mode: DesktopAdaptiveLayoutMode.compact,
                  barLayout: BarLayout.floatingGlass,
                  mruWindows: const [],
                  visibleWindows: const [],
                  topWindow: null,
                  dockApps: const [],
                  launcherApps: const [],
                  showDesktopOnly: false,
                  allAppsOpen: false,
                  presenceState: PresenceState.idle,
                  buildWindowViewHost: (_) => const SizedBox.shrink(),
                  onLaunchApp: (_) {},
                  onToggleShowDesktop: () {},
                  onFocusWindow: (_) {},
                  onCloseWindow: (_) {},
                  onAutoArrange: () {},
                  onTogglePalette: () {},
                  onSetAllAppsOpen: (_) {},
                  onClearOverlays: () {},
                  guestChrome: const DesktopGuestChromeConfig(showPill: false),
                  place: CompactPlace.you,
                  onSelectPlace: (_) {},
                  sovereignHardware: hw,
                ),
              ),
            ),
          ),
        );
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 50));
        expect(tester.takeException(), isNull);
        expect(
          find.byKey(const ValueKey('sovereign-phone-status-bar')),
          findsOneWidget,
        );
        expect(
          find.byKey(const ValueKey('sovereign-phone-privacy-dot')),
          findsOneWidget,
        );
        expect(find.text('5G NR'), findsWidgets);
        expect(find.textContaining('On-Device'), findsWidgets);
      }

      // Transition through Tier 1 (Home RTX $0) and Tier 2 (Attested Cloud TEE)
      hw.setActiveComputeTier(ActiveMobileComputeTier.homeRtxZeroCost);
      await tester.pump();
      expect(find.textContaining('Home RTX · \$0'), findsWidgets);

      hw.setActiveComputeTier(ActiveMobileComputeTier.confidentialCloudMetered);
      await tester.pump();
      expect(find.textContaining('Attested Cloud TEE'), findsWidgets);

      // Toggle Airplane Mode on CompactYouPage
      await tester.tap(
        find.byKey(const ValueKey('compact-you-airplane-toggle')),
      );
      await tester.pump();
      expect(hw.snapshot.airplaneMode, isTrue);
      expect(hw.snapshot.cellularDataConnected, isFalse);

      // Camera stops -> privacy dot immediately disappears from Phone status bar and OsBar tray pill
      hw.setPrivacyCaptureState(cameraActive: false, microphoneActive: false);
      await tester.pump();
      expect(
        find.byKey(const ValueKey('sovereign-phone-privacy-dot')),
        findsNothing,
      );
    },
  );

  testWidgets(
    'StrongBox 1-tap Lockdown disables AFU biometric button and requires Weaver PIN',
    (tester) async {
      const ch = MethodChannel(
        'intochat.os/hardware.lockdown_test',
        JSONMethodCodec(),
      );
      TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
          .setMockMethodCallHandler(ch, (_) async => true);
      addTearDown(
        () => TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
            .setMockMethodCallHandler(ch, null),
      );
      final hw = SovereignHardwareController(
        channel: ch,
        idleLockTimeout: Duration.zero,
        initialSnapshot: const SovereignHardwareSnapshot(
          available: true,
          biometricUnlockAvailableAfu: true,
          cameraCaptureActive: true,
        ),
        unlockVerifier: (cred) async => cred == '948271',
      );
      addTearDown(hw.dispose);

      // Desktop OsBar tray pill also shows green privacy dot when camera active
      await tester.pumpWidget(
        MaterialApp(
          home: UiSeedThemeScope(
            seeds: UiThemeSeeds.warmPaper,
            child: Scaffold(
              body: Column(
                children: [
                  SovereignHardwareTrayPill(controller: hw, onTap: () {}),
                  Expanded(child: SovereignLockOverlay(controller: hw)),
                ],
              ),
            ),
          ),
        ),
      );
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 50));
      expect(
        find.byKey(const ValueKey('os-bar-privacy-sensor-dot')),
        findsOneWidget,
      );
      expect(
        find.byKey(const ValueKey('sovereign-lock-biometric-button')),
        findsOneWidget,
      );

      // Engage 1-tap Lockdown -> biometric button vanishes immediately!
      await hw.engageLockdownRequirePin();
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 50));
      expect(hw.isLocked, isTrue);
      expect(
        find.byKey(const ValueKey('sovereign-lock-biometric-button')),
        findsNothing,
      );
      expect(await hw.attemptBiometricUnlock(), isFalse);
      expect(await hw.attemptUnlock('948271'), isTrue);
      expect(hw.isLocked, isFalse);
    },
  );

  testWidgets(
    'ComputeUsagePanel renders cryptographic enclave attestation proof card across execution tiers',
    (tester) async {
      final tierLabels = [
        'Local RTX 5080 (\$0)',
        'Home RTX via WireGuard (\$0)',
        'Attested NVIDIA H200 TEE',
      ];

      for (final tierLabel in tierLabels) {
        final client = IntoChatOSUiClient(
          baseUri: Uri.parse('http://localhost:5080'),
          httpClient: MockClient((_) async {
            return http.Response(
              jsonEncode({
                'balanceMicros': 48500000,
                'spentMicros': 1500000,
                'rows': [
                  {
                    'key': 'confidential-llama-3.3-70b-h200',
                    'micros': 1500000,
                    'count': 3,
                  },
                ],
                'enclaveAttestation': {
                  'activeExecutionTier': tierLabel,
                  'cpuTeeKind': 'amd-sev-snp',
                  'gpuTeeKind': 'nvidia-cc-h200',
                  'dmVerityRootHash': '8f4c9a329610db17bc3eea3751d644362414689c3998bc5657288be38f7103b8',
                  'launchMeasurementHex': 'aabbccddeeff00112233445566778899',
                  'verifiedAtUtc': '2026-12-13T08:45:00Z',
                  'rawQuoteJson':
                      '{"cpuTee":"amd-sev-snp","gpuTee":"nvidia-cc-h200"}',
                },
              }),
              200,
            );
          }),
        );

        await tester.pumpWidget(
          MaterialApp(
            home: Scaffold(
              body: SizedBox(
                width: 480,
                height: 600,
                child: ComputeUsagePanel(
                  client: client,
                  workspaceId: 'local',
                  workspaceName: 'local',
                  onClose: () {},
                ),
              ),
            ),
          ),
        );
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 50));

        expect(
          find.byKey(const ValueKey('verified-enclave-receipt-card')),
          findsOneWidget,
        );
        expect(find.text(tierLabel), findsOneWidget);
        expect(
          find.textContaining('amd-sev-snp + nvidia-cc-h200 · Operator Blind'),
          findsOneWidget,
        );
        expect(
          find.textContaining('Verified UKI Root 8f4c9a329610db17…'),
          findsOneWidget,
        );
      }
    },
  );
}
