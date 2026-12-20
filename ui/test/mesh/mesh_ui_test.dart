import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:intochat_os_flutter_shell/src/mesh/knowledge_pack_browser.dart';
import 'package:intochat_os_flutter_shell/src/mesh/mesh_models.dart';
import 'package:intochat_os_flutter_shell/src/mesh/mesh_offline_outbox.dart';
import 'package:intochat_os_flutter_shell/src/mesh/mesh_pairing_panel.dart';
import 'package:intochat_os_flutter_shell/src/mesh/mesh_workspace_client.dart';
import 'package:intochat_os_flutter_shell/src/mesh/mesh_workspace_view.dart';
import 'package:intochat_os_flutter_shell/src/theme/colors/ui_colors.dart';
import 'package:intochat_os_flutter_shell/src/theme/tokens/ui_tokens.dart';

Widget _wrapWithTheme(Widget child) => MaterialApp(
  theme: ThemeData(
    useMaterial3: true,
    extensions: <ThemeExtension<dynamic>>[
      UiColors.warmPaperLight,
      UiTokens.defaults,
    ],
  ),
  home: Scaffold(body: SingleChildScrollView(child: child)),
);

void main() {
  group('mesh_models', () {
    test('extension types validate and format short labels', () {
      const brainId = MeshBrainId('brain-1234567890abcdef');
      const cid = MeshContentCid('bafybeigdyrzt5sfp7udm7hu76uh7y26nf3efuylq');
      const emptyId = MeshBrainId('   ');

      expect(brainId.isValid, isTrue);
      expect(brainId.shortLabel, 'brain-123456...');
      expect(cid.isValid, isTrue);
      expect(cid.shortCid, 'bafybeigdyrzt5sf...');
      expect(emptyId.isValid, isFalse);
    });

    test('sealed MeshSyncEvent supports exhaustive pattern matching', () {
      final now = DateTime.utc(2026, 12, 19);
      final events = <MeshSyncEvent>[
        PeerPaired(
          brainId: const MeshBrainId('brain-a'),
          displayName: 'Laptop',
          transport: MeshPairingTransport.mdns,
          occurredAtUtc: now,
        ),
        PackMounted(
          cid: const MeshContentCid('bafy123'),
          packName: 'Core Pack',
          mounted: true,
          occurredAtUtc: now,
        ),
        OutboxFlushed(flushedCount: 2, remainingCount: 0, occurredAtUtc: now),
      ];

      final labels = events
          .map(
            (event) => switch (event) {
              PeerPaired(:final displayName) => 'peer:$displayName',
              PackMounted(:final packName, :final mounted) =>
                'pack:$packName:$mounted',
              OutboxFlushed(:final flushedCount) => 'flushed:$flushedCount',
            },
          )
          .toList();

      expect(labels, <String>[
        'peer:Laptop',
        'pack:Core Pack:true',
        'flushed:2',
      ]);
    });
  });

  group('MeshOfflineOutbox', () {
    OfflineMutationEntry entry(String id, String op) => OfflineMutationEntry(
      mutationId: id,
      brainId: const MeshBrainId('brain-local'),
      operation: op,
      payloadJson: '{"id":"$id"}',
      enqueuedAtUtc: DateTime.utc(2026, 12, 19),
    );

    test('enqueues idempotently and deduplicates by mutationId', () {
      final outbox = MeshOfflineOutbox();

      expect(outbox.enqueue(entry('m-1', 'put')), isTrue);
      expect(outbox.enqueue(entry('m-1', 'put')), isFalse);
      expect(outbox.enqueue(entry('   ', 'put')), isFalse);
      expect(outbox.enqueue(entry('m-2', 'delete')), isTrue);
      expect(outbox.length, 2);
      expect(outbox.containsMutation('m-1'), isTrue);
    });

    test('flushes in deterministic FIFO order and stops on failure', () async {
      final outbox = MeshOfflineOutbox();
      outbox.enqueue(entry('m-1', 'op1'));
      outbox.enqueue(entry('m-2', 'op2'));
      outbox.enqueue(entry('m-3', 'op3'));

      final dispatched = <String>[];
      final fixedTime = DateTime.utc(2026, 12, 19, 12);
      final firstResult = await outbox.flush((item) async {
        dispatched.add(item.mutationId);
        return item.mutationId != 'm-2';
      }, clock: () => fixedTime);

      expect(firstResult.flushedCount, 1);
      expect(firstResult.remainingCount, 2);
      expect(firstResult.occurredAtUtc, fixedTime);
      expect(dispatched, <String>['m-1', 'm-2']);
      expect(outbox.pending.map((e) => e.mutationId).toList(), <String>[
        'm-2',
        'm-3',
      ]);
      expect(outbox.enqueue(entry('m-1', 'op1')), isFalse);

      final secondResult = await outbox.flush((item) async => true);
      expect(secondResult.flushedCount, 2);
      expect(secondResult.remainingCount, 0);
      expect(outbox.isEmpty, isTrue);

      outbox.clear();
      expect(outbox.containsMutation('m-1'), isFalse);
    });
  });

  group('MeshPairingPanel', () {
    testWidgets('renders pairing info, peers, and triggers actions', (
      tester,
    ) async {
      var qrTapped = false;
      var mdnsTapped = false;
      var recoverTapped = false;
      MeshPeerSummary? selectedPeer;

      final peer = MeshPeerSummary(
        brainId: const MeshBrainId('brain-peer-01'),
        displayName: 'Studio Desktop',
        transport: MeshPairingTransport.mdns,
        isOnline: true,
        lastSeenUtc: DateTime.utc(2026, 12, 19),
      );

      await tester.pumpWidget(
        _wrapWithTheme(
          MeshPairingPanel(
            localBrainId: const MeshBrainId('brain-local-123456'),
            pairingCode: 'INTO-9482-MESH',
            peers: <MeshPeerSummary>[peer],
            onPairViaQr: () => qrTapped = true,
            onDiscoverMdns: () => mdnsTapped = true,
            onRecoverIdentity: () => recoverTapped = true,
            onSelectPeer: (value) => selectedPeer = value,
          ),
        ),
      );

      expect(find.text('Peer Pairing & Recovery Center'), findsOneWidget);
      expect(find.text('INTO-9482-MESH'), findsOneWidget);
      expect(find.text('Studio Desktop'), findsOneWidget);
      expect(find.text('MDNS'), findsOneWidget);

      await tester.tap(find.text('Pair QR'));
      await tester.tap(find.text('Scan mDNS'));
      await tester.tap(find.text('Recover Key'));
      await tester.tap(find.text('Studio Desktop'));
      await tester.pump();

      expect(qrTapped, isTrue);
      expect(mdnsTapped, isTrue);
      expect(recoverTapped, isTrue);
      expect(selectedPeer?.brainId, peer.brainId);
    });
  });

  group('KnowledgePackBrowser', () {
    testWidgets('renders pack metadata, trust score, and mount toggle', (
      tester,
    ) async {
      KnowledgePackSummary? toggledPack;
      bool? toggledState;

      const pack = KnowledgePackSummary(
        cid: MeshContentCid('bafybeigdyrzt5sfp7udm7hu76uh7y26nf3efuylq'),
        name: 'Distributed Systems Pack',
        eigenTrustScore: 0.94,
        sizeBytes: 4096,
        isMounted: false,
      );

      await tester.pumpWidget(
        _wrapWithTheme(
          KnowledgePackBrowser(
            packs: const <KnowledgePackSummary>[pack],
            onToggleMount: (item, mount) {
              toggledPack = item;
              toggledState = mount;
            },
          ),
        ),
      );

      expect(find.text('Knowledge Pack Browser'), findsOneWidget);
      expect(find.text('Distributed Systems Pack'), findsOneWidget);
      expect(find.text('CID bafybeigdyrzt5sf...'), findsOneWidget);
      expect(find.text('Trust 0.94'), findsOneWidget);

      await tester.tap(find.byType(Switch));
      await tester.pump();

      expect(toggledPack?.cid, pack.cid);
      expect(toggledState, isTrue);
    });
  });

  group('MeshWorkspaceView', () {
    testWidgets('loads peers, packs, and outbox from MeshWorkspaceClient', (
      tester,
    ) async {
      final mockHttp = MockClient((request) async {
        return switch (request.url.path) {
          '/api/mesh/lan-peers' || '/api/mesh/lan/peers' => http.Response(
            jsonEncode(<String, Object?>{
              'peers': <Map<String, Object?>>[
                <String, Object?>{
                  'brainId': 'brain-peer-99',
                  'displayName': 'Lab Node',
                  'transport': 'mdns',
                  'isOnline': true,
                },
              ],
            }),
            200,
          ),
          '/api/mesh/skills/search' => http.Response(
            jsonEncode(<String, Object?>{
              'packs': <Map<String, Object?>>[
                <String, Object?>{
                  'cid': 'bafy-pack-01',
                  'name': 'Sovereign Core',
                  'eigenTrustScore': 0.91,
                  'sizeBytes': 2048,
                  'isMounted': false,
                },
              ],
            }),
            200,
          ),
          '/api/mesh/outbox' => http.Response(
            jsonEncode(<String, Object?>{'entries': const <Object>[]}),
            200,
          ),
          _ => http.Response('{}', 200),
        };
      });

      final client = MeshWorkspaceClient(
        apiBaseUrl: 'http://127.0.0.1:5000',
        httpClient: mockHttp,
      );

      await tester.pumpWidget(
        MaterialApp(
          theme: ThemeData(
            useMaterial3: true,
            extensions: <ThemeExtension<dynamic>>[
              UiColors.warmPaperLight,
              UiTokens.defaults,
            ],
          ),
          home: Scaffold(
            body: MeshWorkspaceView(
              apiBaseUrl: 'http://127.0.0.1:5000',
              localBrainId: const MeshBrainId('brain-local-01'),
              client: client,
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Sovereign Mesh'), findsOneWidget);
      expect(find.text('Lab Node'), findsOneWidget);

      await tester.tap(find.text('Knowledge Packs'));
      await tester.pumpAndSettle();
      expect(find.text('Sovereign Core'), findsOneWidget);

      await tester.tap(find.text('Outbox (0)'));
      await tester.pumpAndSettle();
      expect(find.text('No pending offline mutations.'), findsOneWidget);
    });
  });
}
