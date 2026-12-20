import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/auth/brain_connection_setup_screen.dart';
import 'package:intochat_os_flutter_shell/auth/brain_session_gate.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/src/mesh/lan_beacon_scanner_io.dart';
import 'package:shared_preferences/shared_preferences.dart';

void main() {
  setUp(() {
    SharedPreferences.setMockInitialValues(const <String, Object>{});
    IntoChatOSHostEnv.forgetUiBase();
  });

  test('SovereignPeerInvite parses base64url peer card and prioritizes HTTPS endpoint hints', () {
    final cardJson = jsonEncode(<String, Object?>{
      'brainId': 'owner-workstation',
      'displayName': 'Desktop RTX 5080',
      'peerSigningSpkiBase64': base64Encode(List<int>.filled(64, 7)),
      'wireGuardCurve25519PublicKeyBase64': base64Encode(
        List<int>.filled(32, 9),
      ),
      'endpointHints': <String>[
        'wg://203.0.113.10:51820',
        'https://192.168.1.44:7443/mesh/v1/edge/',
      ],
      'signatureBase64': base64Encode(List<int>.filled(64, 3)),
    });
    final encoded = base64UrlEncode(utf8.encode(cardJson)).replaceAll('=', '');
    final inviteUri = 'intochat://peer/v1?$encoded';

    final parsed = SovereignPeerInvite.tryParse(inviteUri);
    expect(parsed, isNotNull);
    expect(parsed!.brainId, 'owner-workstation');
    expect(parsed.displayName, 'Desktop RTX 5080');
    expect(
      parsed.resolvePrimaryUiBaseUri().toString(),
      'https://192.168.1.44:7443/mesh/v1/edge/',
    );
  });

  test('parseLanBeaconPayload parses signed C# LanMeshBeacon JSON and rejects unsigned packets', () {
    final signedBytes = utf8.encode(
      jsonEncode(<String, Object?>{
        'BrainId': 'desktop-brain-a',
        'HostName': 'WORKSTATION-PC',
        'MeshPort': 7443,
        'TimestampUnixMs': DateTime.now().millisecondsSinceEpoch,
        'Nonce16': base64Encode(List<int>.filled(16, 1)),
        'SignerPublicKeySpki': base64Encode(List<int>.filled(65, 2)),
        'Signature': base64Encode(List<int>.filled(64, 3)),
      }),
    );
    final brain = parseLanBeaconPayload(
      signedBytes,
      senderAddress: '192.168.1.50',
    );
    expect(brain, isNotNull);
    expect(brain!.brainId, 'desktop-brain-a');
    expect(brain.hostName, 'WORKSTATION-PC');
    expect(brain.toHttpKernelUri().toString(), 'http://192.168.1.50:5080');
    expect(
      brain.toMeshEdgeUri().toString(),
      'https://192.168.1.50:7443/mesh/v1/edge/',
    );

    final unsignedBytes = utf8.encode(
      jsonEncode(<String, Object?>{
        'BrainId': 'spoofed-brain',
        'HostName': 'SPOOF',
        'MeshPort': 7443,
      }),
    );
    expect(
      parseLanBeaconPayload(unsignedBytes, senderAddress: '192.168.1.99'),
      isNull,
    );
  });

  testWidgets(
    'BrainSessionGate cold-boots into BrainConnectionSetupScreen when INTOCHATOS_UI_BASE is unset and remembers chosen target',
    (tester) async {
      await tester.pumpWidget(
        BrainSessionGate(
          isWebBrowser: false,
          readLocalAccount: (_) async => null,
          scanLanPeers: () async => <DiscoveredLanBrain>[
            DiscoveredLanBrain(
              brainId: 'pc-lan',
              hostName: 'Office-PC',
              address: '192.168.1.77',
              meshPort: 7443,
              observedAtUtc: DateTime.utc(2026, 12, 20),
            ),
          ],
          builder: (_, _, _) => const SizedBox.shrink(),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.byType(BrainConnectionSetupScreen), findsOneWidget);
      expect(find.text('Choose where your Brain runs'), findsOneWidget);
      expect(find.byKey(const Key('brain-setup-lan-pc-lan')), findsOneWidget);

      await tester.ensureVisible(
        find.byKey(const Key('brain-setup-connect-cloud')),
      );
      await tester.tap(find.byKey(const Key('brain-setup-connect-cloud')));
      await tester.pumpAndSettle();

      expect(
        IntoChatOSHostEnv.resolveUiBaseRaw(processEnvironment: const {}),
        'https://app.intochat.io',
      );
    },
  );
}
