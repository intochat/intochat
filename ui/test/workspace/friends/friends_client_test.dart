import 'dart:async';

import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/workspace/friends/friends_client.dart';

void main() {
  group('BrainFriendsClient', () {
    test('routes all 10 RPCs to friends / friends and parses C# Web camelCase payloads', () async {
      final calls = <(String, String, String, List<Object?>)>[];
      final signalController =
          StreamController<Map<String, dynamic>>.broadcast();
      addTearDown(signalController.close);

      final watched = <(String, String, String)>[];

      final session = BrainSessionController(
        brainId: 'brain-owner',
        callNeuron: (contract, key, method, args) async {
          calls.add((contract, key, method, List<Object?>.of(args)));
          switch (method) {
            case 'GetDirectory':
              return {
                'ownHandle': '@alice',
                'ownDisplayName': 'Alice Mercer',
                'friends': [
                  {
                    'account': 'acct-bob',
                    'brain': 'brain-bob',
                    'handle': 'bob',
                    'displayName': 'Bob Lin',
                    'since': '2026-04-01T10:00:00Z',
                    'directThreadId': 'dm-alice-bob',
                    'hasPublicKeys': true,
                    'online': true,
                    'statusLine': 'Ino workspace',
                  },
                ],
                'incomingRequests': [
                  {
                    'requestId': 'req-in-1',
                    'fromAccount': 'acct-claire',
                    'fromBrain': 'brain-claire',
                    'fromHandle': '@claire',
                    'fromName': 'Claire',
                    'toAccount': 'acct-alice',
                    'toBrain': 'brain-owner',
                    'toHandle': 'alice',
                    'createdAt': '2026-04-02T12:00:00Z',
                    'status': 'Pending',
                    'note': 'Met at demo day',
                  },
                ],
                'outgoingRequests': [
                  {
                    'requestId': 'req-out-1',
                    'fromAccount': 'acct-alice',
                    'fromBrain': 'brain-owner',
                    'fromHandle': 'alice',
                    'fromName': 'Alice Mercer',
                    'toAccount': 'acct-dan',
                    'toBrain': 'brain-dan',
                    'toHandle': 'dan',
                    'toName': 'Dan Park',
                    'createdAt': '2026-04-02T13:00:00Z',
                    'status': 'Pending',
                  },
                ],
                'activeCodes': [
                  {
                    'code': 'K7M4-P9Q2-R3S8',
                    'expiresAt': '2026-12-05T03:00:00Z',
                    'isShortCode': true,
                  },
                ],
              };
            case 'MintShortCode':
              // Mirrors NeuronChannel.call decoding a plain JSON string `"ABCD-EFGH-JKMN"` into `{'value': ...}`.
              return {'value': 'ABCD-EFGH-JKMN'};
            case 'Redeem':
              return {
                'account': 'acct-eve',
                'brain': 'brain-eve',
                'handle': 'eve',
                'displayName': 'Eve Sato',
                'directThreadId': 'dm-alice-eve',
                'hasPublicKeys': true,
              };
            case 'LookupHandle':
              return {
                'handle': '@frank',
                'found': true,
                'brain': 'brain-frank',
                'displayName': 'Frank Wu',
                'alreadyFriend': false,
                'hasPendingRequest': false,
              };
            case 'SendFriendRequest':
              return {
                'requestId': 'req-out-2',
                'fromAccount': 'acct-alice',
                'fromBrain': 'brain-owner',
                'fromHandle': 'alice',
                'fromName': 'Alice Mercer',
                'toAccount': 'acct-frank',
                'toBrain': 'brain-frank',
                'toHandle': 'frank',
                'toName': 'Frank Wu',
                'status': 'Pending',
                'note': 'Hey Frank!',
              };
            case 'AcceptFriendRequest':
              return {
                'account': 'acct-claire',
                'brain': 'brain-claire',
                'handle': 'claire',
                'displayName': 'Claire',
                'directThreadId': 'dm-alice-claire',
                'hasPublicKeys': true,
              };
            default:
              return const {};
          }
        },
        watchSignal: (contract, key, signal) {
          watched.add((contract, key, signal));
          return signalController.stream;
        },
      );
      addTearDown(session.dispose);

      final client = BrainFriendsClient(session: session);

      final directory = await client.getDirectory();
      expect(directory.ownHandle, 'alice');
      expect(directory.ownDisplayName, 'Alice Mercer');
      expect(directory.friends, hasLength(1));
      expect(directory.friends.single.account, 'acct-bob');
      expect(directory.friends.single.atHandle, '@bob');
      expect(directory.friends.single.brainId, 'brain-bob');
      expect(directory.friends.single.directThreadId, 'dm-alice-bob');
      expect(directory.friends.single.dmConversationId, 'dm-alice-bob');
      expect(directory.friends.single.hasPublicKeys, isTrue);
      expect(directory.friends.single.online, isTrue);
      expect(directory.pendingIncoming.single.requestId, 'req-in-1');
      expect(directory.pendingIncoming.single.note, 'Met at demo day');
      expect(directory.pendingOutgoing.single.toHandle, 'dan');
      expect(directory.activeCodes.single.code, 'K7M4-P9Q2-R3S8');
      expect(directory.activeCodes.single.isShortCode, isTrue);

      final minted = await client.mintShortCode();
      expect(minted.code, 'ABCD-EFGH-JKMN');
      expect(minted.expiresAt, isNotNull);
      expect(minted.isShortCode, isTrue);

      await client.revokeCode('ABCD-EFGH-JKMN');
      final redeemed = await client.redeemCode('W8N2-X5R9-T4V6');
      expect(redeemed.displayName, 'Eve Sato');
      expect(redeemed.directThreadId, 'dm-alice-eve');
      expect(redeemed.hasPublicKeys, isTrue);

      final lookup = await client.lookupHandle('@frank');
      expect(lookup.found, isTrue);
      expect(lookup.handle, 'frank');
      expect(lookup.brainId, 'brain-frank');
      expect(lookup.displayName, 'Frank Wu');

      final sent = await client.sendFriendRequest('@frank', note: 'Hey Frank!');
      expect(sent.requestId, 'req-out-2');
      expect(sent.note, 'Hey Frank!');

      final accepted = await client.acceptFriendRequest('req-in-1');
      expect(accepted.handle, 'claire');
      expect(accepted.directThreadId, 'dm-alice-claire');

      await client.declineFriendRequest('req-in-2');
      await client.cancelFriendRequest('req-out-1');
      await client.unfriend('acct-bob');

      // Watch friends.changed signal with { action, subjectId } payload
      final events = <Map<String, dynamic>>[];
      final sub = client.watchChanges().listen(events.add);
      signalController.add({'action': 'accepted', 'subjectId': 'req-in-1'});
      await Future<void>.delayed(Duration.zero);
      await sub.cancel();

      expect(watched, [('friends', 'friends', 'friends.changed')]);
      expect(events, hasLength(1));
      expect(events.single['action'], 'accepted');
      expect(events.single['subjectId'], 'req-in-1');

      // Verify all 10 calls targeted contract 'friends' and key 'friends'
      expect(calls.map((c) => c.$3).toList(), [
        'GetDirectory',
        'MintShortCode',
        'Revoke',
        'Redeem',
        'LookupHandle',
        'SendFriendRequest',
        'AcceptFriendRequest',
        'DeclineFriendRequest',
        'CancelFriendRequest',
        'Unfriend',
      ]);
      for (final call in calls) {
        expect(call.$1, 'friends');
        expect(call.$2, 'friends');
      }
    });

    test('ActiveFriendCodeDto.fromRaw parses bare JSON strings, wrapped values, and objects', () {
      final fallback = DateTime.utc(2026, 12, 5, 3, 15, 0);

      final bare = ActiveFriendCodeDto.fromRaw(
        'ABCD-EFGH-JKMN',
        fallbackExpiresAt: fallback,
      );
      expect(bare.code, 'ABCD-EFGH-JKMN');
      expect(bare.expiresAt, fallback);
      expect(bare.isShortCode, isTrue);

      final wrapped = ActiveFriendCodeDto.fromRaw({
        'value': 'W8N2-X5R9-T4V6',
      }, fallbackExpiresAt: fallback);
      expect(wrapped.code, 'W8N2-X5R9-T4V6');
      expect(wrapped.expiresAt, fallback);

      final nestedValueObject = ActiveFriendCodeDto.fromRaw({
        'value': {'value': 'P2Q3-R4S5-T6U7'},
      }, fallbackExpiresAt: fallback);
      expect(nestedValueObject.code, 'P2Q3-R4S5-T6U7');
      expect(nestedValueObject.expiresAt, fallback);

      final obj = ActiveFriendCodeDto.fromRaw({
        'code': 'Z9Y8-X7W6-V5U4',
        'expiresAt': '2026-12-05T04:00:00Z',
        'isShortCode': false,
      });
      expect(obj.code, 'Z9Y8-X7W6-V5U4');
      expect(obj.expiresAt, DateTime.utc(2026, 12, 5, 4, 0, 0));
      expect(obj.isShortCode, isFalse);
    });

    test(
      'parses PascalCase JSON and nested value wrappers defensively',
      () async {
        final session = BrainSessionController(
          brainId: 'brain-pascal',
          callNeuron: (contract, key, method, args) async {
            return {
              'Value': {
                'OwnHandle': 'nina',
                'OwnDisplayName': 'Nina Patel',
                'Friends': [
                  {
                    'Account': {'Value': 'acct-omar'},
                    'Handle': 'omar',
                    'DisplayName': 'Omar Aziz',
                    'Brain': {'Value': 'brain-omar'},
                    'DirectThreadId': 'dm-nina-omar',
                    'HasPublicKeys': true,
                    'Online': false,
                  },
                ],
                'IncomingRequests': [
                  {
                    'RequestId': 'req-p1',
                    'FromAccount': {'Value': 'acct-zoe'},
                    'FromBrain': {'Value': 'brain-zoe'},
                    'FromHandle': 'zoe',
                    'FromName': 'Zoe',
                    'ToAccount': {'Value': 'acct-nina'},
                    'ToBrain': {'Value': 'brain-pascal'},
                    'ToHandle': 'nina',
                    'Status': 'Pending',
                  },
                ],
                'OutgoingRequests': const <Object?>[],
                'ActiveCodes': [
                  {
                    'Code': {'Value': 'P2Q3-R4S5'},
                    'ExpiresAtUtc': '2026-12-06T00:00:00Z',
                    'IsShortCode': true,
                  },
                ],
              },
            };
          },
        );
        addTearDown(session.dispose);

        final client = BrainFriendsClient(session: session);
        final dir = await client.getDirectory();

        expect(dir.ownHandle, 'nina');
        expect(dir.ownDisplayName, 'Nina Patel');
        expect(dir.friends.single.account, 'acct-omar');
        expect(dir.friends.single.displayName, 'Omar Aziz');
        expect(dir.friends.single.brainId, 'brain-omar');
        expect(dir.friends.single.directThreadId, 'dm-nina-omar');
        expect(dir.friends.single.hasPublicKeys, isTrue);
        expect(dir.pendingIncoming.single.requestId, 'req-p1');
        expect(dir.activeCodes.single.code, 'P2Q3-R4S5');
        expect(dir.activeCodes.single.expiresAt, isNotNull);
        expect(dir.activeCodes.single.isShortCode, isTrue);
      },
    );
  });
}
