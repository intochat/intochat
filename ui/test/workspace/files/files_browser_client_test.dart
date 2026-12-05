import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/workspace/files/files_browser_client.dart';

void main() {
  test('BrainFilesBrowserClient unwraps value arrays, reads itemId, and sends RPC mutations', () async {
    final recorded =
        <(String contract, String key, String method, List<Object?> args)>[];

    final session = BrainSessionController(
      brainId: 'brain-1',
      callNeuron: (contract, key, method, args) async {
        recorded.add((contract, key, method, List<Object?>.of(args)));
        switch (method) {
          case 'ListStorages':
            return {
              'value': [
                {
                  'connection': 'workspace',
                  'label': 'Workspace',
                  'kind': 'workspace',
                  'flags': ['writable'],
                  'usedBytes': 100,
                  'totalBytes': 1000,
                },
              ],
            };
          case 'Browse':
            return {
              'connection': 'workspace',
              'folderId': 'dir-1',
              'breadcrumbs': [
                {'connection': 'workspace', 'itemId': 'dir-1', 'name': 'Docs'},
              ],
              'items': [
                {
                  'connection': 'workspace',
                  'itemId': 'file-42',
                  'name': 'plan.md',
                  'kind': 'file',
                  'sizeBytes': 256,
                  'flags': ['writable'],
                  'neuronUri': 'neuron://storage/workspace/file-42',
                },
              ],
            };
          case 'ListOperations':
            return {
              'value': [
                {
                  'id': 'op-9',
                  'label': 'Uploading plan.md',
                  'fraction': 0.5,
                  'done': false,
                  'failed': false,
                  'status': 'Running',
                },
              ],
            };
          default:
            return {'id': 'op-1', 'done': true};
        }
      },
    );
    addTearDown(session.dispose);

    final client = BrainFilesBrowserClient(session: session);

    final storages = await client.listStorages();
    expect(storages.length, 1);
    expect(storages.single.connection, 'workspace');

    final page = await client.browse(
      connection: 'workspace',
      folderId: 'dir-1',
    );
    expect(page.breadcrumbs.single.id, 'dir-1');
    expect(page.items.single.id, 'file-42');
    expect(page.items.single.flags, ['writable']);

    final ops = await client.listOperations();
    expect(ops.length, 1);
    expect(ops.single.id, 'op-9');

    await client.createFolder(connection: 'workspace', name: 'Specs');
    await client.writeText(
      connection: 'workspace',
      parentFolderId: 'dir-1',
      name: 'a.txt',
      content: 'hello',
      conflict: 'overwrite',
    );
    await client.rename(
      connection: 'workspace',
      itemId: 'file-42',
      newName: 'plan-v2.md',
    );
    await client.transfer(
      sourceConnection: 'workspace',
      sourceItemId: 'file-42',
      destConnection: 'workspace',
      isMove: true,
      conflict: 'rename',
    );
    await client.trash(connection: 'workspace', itemId: 'file-42');
    await client.cancelOperation('op-9');

    final rpcCalls = [
      for (final r in recorded.skip(3)) [r.$1, r.$2, r.$3, r.$4],
    ];
    expect(rpcCalls, [
      [
        'files.browser',
        'default',
        'CreateFolder',
        ['workspace', '', 'Specs'],
      ],
      [
        'files.browser',
        'default',
        'WriteTextFile',
        ['workspace', 'dir-1', 'a.txt', 'hello', 2],
      ],
      [
        'files.browser',
        'default',
        'Rename',
        ['workspace', 'file-42', 'plan-v2.md'],
      ],
      [
        'files.browser',
        'default',
        'Transfer',
        ['workspace', 'file-42', 'workspace', '', true, 1],
      ],
      [
        'files.browser',
        'default',
        'Trash',
        ['workspace', 'file-42'],
      ],
      [
        'files.browser',
        'default',
        'CancelOperation',
        ['op-9'],
      ],
    ]);
  });

  group('BrainFilesBrowserClient.uploadBytes', () {
    test(
      'performs authenticated 2-step POST upload-ticket then PUT content',
      () async {
        final requests = <http.Request>[];
        final mockHttp = MockClient((request) async {
          requests.add(request);
          if (request.method == 'POST') {
            return http.Response(
              jsonEncode({
                'ticket': 'tok-123',
                'url': '/brains/brain-1/storage/c2Vn/items/dir-1/content/hello%20world.bin?ticket=tok-123',
              }),
              200,
              headers: {'content-type': 'application/json'},
            );
          }
          if (request.method == 'PUT') {
            return http.Response('', 200);
          }
          return http.Response('unexpected', 500);
        });

        const creds = BasicCredentials(username: 'alice', password: 'secret');
        final uiClient = IntoChatOSUiClient(
          baseUri: Uri.parse('https://kernel.local:5050'),
          httpClient: mockHttp,
          credentials: creds,
          presenceToken: 'presence-xyz',
        );
        final session = BrainSessionController(
          brainId: 'brain-1',
          client: uiClient,
        );
        addTearDown(() {
          session.dispose();
          uiClient.close();
        });

        final client = BrainFilesBrowserClient(session: session);
        final payload = Uint8List.fromList([0xde, 0xad, 0xbe, 0xef]);

        await client.uploadBytes(
          uploadTicketBaseUrl:
              '/brains/brain-1/storage/c2Vn/items/dir-1/upload-ticket',
          name: 'hello world.bin',
          bytes: payload,
          mimeType: 'application/x-custom',
        );

        expect(requests.length, 2);

        // Step 1: Authenticated POST to upload-ticket
        final step1 = requests[0];
        expect(step1.method, 'POST');
        expect(
          step1.url.toString(),
          'https://kernel.local:5050/brains/brain-1/storage/c2Vn/items/dir-1/upload-ticket?name=hello+world.bin',
        );
        expect(step1.headers['authorization'], creds.authorizationHeader);
        expect(step1.headers['X-IntoChat-Presence'], 'presence-xyz');
        expect(step1.bodyBytes, isEmpty);

        // Step 2: Authenticated PUT to resolved content URL with raw bytes
        final step2 = requests[1];
        expect(step2.method, 'PUT');
        expect(
          step2.url.toString(),
          'https://kernel.local:5050/brains/brain-1/storage/c2Vn/items/dir-1/content/hello%20world.bin?ticket=tok-123',
        );
        expect(step2.headers['authorization'], creds.authorizationHeader);
        expect(step2.headers['X-IntoChat-Presence'], 'presence-xyz');
        expect(step2.headers['content-type'], 'application/x-custom');
        expect(step2.bodyBytes, payload);
      },
    );

    test(
      'supports absolute URLs, PascalCase ticket keys, and injected httpClient',
      () async {
        final requests = <http.Request>[];
        final mockHttp = MockClient((request) async {
          requests.add(request);
          if (request.method == 'POST') {
            return http.Response(
              jsonEncode({
                'Ticket': 'tok-abs',
                'Url': 'https://cdn.example.test/upload/doc.pdf?ticket=tok-abs',
              }),
              200,
            );
          }
          return http.Response('', 202);
        });

        final session = BrainSessionController(brainId: 'brain-1');
        addTearDown(session.dispose);

        final client = BrainFilesBrowserClient(
          session: session,
          httpClient: mockHttp,
        );
        final payload = Uint8List.fromList([1, 2, 3, 4]);

        await client.uploadBytes(
          uploadTicketBaseUrl:
              'https://api.example.test/storage/items/root/upload-ticket',
          name: 'doc.pdf',
          bytes: payload,
        );

        expect(requests.length, 2);
        expect(
          requests[0].url.toString(),
          'https://api.example.test/storage/items/root/upload-ticket?name=doc.pdf',
        );
        expect(
          requests[1].url.toString(),
          'https://cdn.example.test/upload/doc.pdf?ticket=tok-abs',
        );
        expect(requests[1].headers['content-type'], 'application/octet-stream');
        expect(requests[1].bodyBytes, payload);
      },
    );

    test('fails cleanly on Step 1 403 Forbidden without issuing PUT', () async {
      final methods = <String>[];
      final mockHttp = MockClient((request) async {
        methods.add(request.method);
        return http.Response('That location is not available.', 403);
      });

      final session = BrainSessionController(brainId: 'brain-1');
      addTearDown(session.dispose);

      final client = BrainFilesBrowserClient(
        session: session,
        httpClient: mockHttp,
      );

      await expectLater(
        client.uploadBytes(
          uploadTicketBaseUrl:
              'https://api.example.test/storage/items/root/upload-ticket',
          name: 'secret.txt',
          bytes: Uint8List.fromList([42]),
        ),
        throwsA(
          isA<StateError>().having(
            (e) => e.message,
            'message',
            allOf(contains('403'), contains('That location is not available.')),
          ),
        ),
      );
      expect(methods, ['POST']);
    });

    test(
      'fails cleanly on Step 2 409 Conflict with planId and 500 error',
      () async {
        final session = BrainSessionController(brainId: 'brain-1');
        addTearDown(session.dispose);

        // 409 Conflict with planId
        final conflictClient = BrainFilesBrowserClient(
          session: session,
          httpClient: MockClient((request) async {
            if (request.method == 'POST') {
              return http.Response(
                jsonEncode({'ticket': 't1', 'url': '/content/a.txt?ticket=t1'}),
                200,
              );
            }
            return http.Response(jsonEncode({'planId': 'plan-77'}), 409);
          }),
        );

        await expectLater(
          conflictClient.uploadBytes(
            uploadTicketBaseUrl:
                'https://api.example.test/items/root/upload-ticket',
            name: 'a.txt',
            bytes: Uint8List.fromList([7]),
          ),
          throwsA(
            isA<StateError>().having(
              (e) => e.message,
              'message',
              allOf(contains('409'), contains('plan-77')),
            ),
          ),
        );

        // 500 Internal Server Error
        final errorClient = BrainFilesBrowserClient(
          session: session,
          httpClient: MockClient((request) async {
            if (request.method == 'POST') {
              return http.Response(
                jsonEncode({'ticket': 't2', 'url': '/content/b.txt?ticket=t2'}),
                200,
              );
            }
            return http.Response('disk full', 500);
          }),
        );

        await expectLater(
          errorClient.uploadBytes(
            uploadTicketBaseUrl:
                'https://api.example.test/items/root/upload-ticket',
            name: 'b.txt',
            bytes: Uint8List.fromList([8]),
          ),
          throwsA(
            isA<StateError>().having(
              (e) => e.message,
              'message',
              allOf(contains('500'), contains('disk full')),
            ),
          ),
        );
      },
    );
  });
}
