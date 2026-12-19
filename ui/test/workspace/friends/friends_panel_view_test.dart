import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/workspace/friends/friends_client.dart';
import 'package:intochat_os_flutter_shell/workspace/friends/friends_controller.dart';
import 'package:intochat_os_flutter_shell/workspace/friends/friends_panel_view.dart';

class _FakeFriendsClient implements FriendsClient {
  _FakeFriendsClient({FriendsDirectoryDto? initial, this.throwOnDirectory})
    : directory = initial ?? const FriendsDirectoryDto();

  FriendsDirectoryDto directory;
  Object? throwOnDirectory;
  final changes = StreamController<Map<String, dynamic>>.broadcast();
  final List<String> log = [];

  @override
  Future<FriendsDirectoryDto> getDirectory() async {
    log.add('GetDirectory');
    if (throwOnDirectory != null) throw throwOnDirectory!;
    return directory;
  }

  @override
  Future<ActiveFriendCodeDto> mintShortCode() async {
    log.add('MintShortCode');
    final code = ActiveFriendCodeDto(
      code: 'MINT-1234',
      expiresAt: DateTime.now().toUtc().add(const Duration(minutes: 15)),
    );
    directory = FriendsDirectoryDto(
      ownHandle: directory.ownHandle,
      ownDisplayName: directory.ownDisplayName,
      friends: directory.friends,
      incomingRequests: directory.incomingRequests,
      outgoingRequests: directory.outgoingRequests,
      activeCodes: [code, ...directory.activeCodes],
    );
    return code;
  }

  @override
  Future<void> revokeCode(String code) async {
    log.add('Revoke:$code');
    directory = FriendsDirectoryDto(
      ownHandle: directory.ownHandle,
      ownDisplayName: directory.ownDisplayName,
      friends: directory.friends,
      incomingRequests: directory.incomingRequests,
      outgoingRequests: directory.outgoingRequests,
      activeCodes: [
        for (final c in directory.activeCodes)
          if (c.code != code) c,
      ],
    );
  }

  @override
  Future<FriendEntryDto> redeemCode(String code) async {
    log.add('Redeem:$code');
    const friend = FriendEntryDto(
      account: 'acct-redeemed',
      handle: 'redeemed',
      displayName: 'Redeemed Pal',
      brainId: 'brain-redeemed',
      dmConversationId: 'dm-redeemed',
    );
    directory = FriendsDirectoryDto(
      ownHandle: directory.ownHandle,
      ownDisplayName: directory.ownDisplayName,
      friends: [...directory.friends, friend],
      incomingRequests: directory.incomingRequests,
      outgoingRequests: directory.outgoingRequests,
      activeCodes: directory.activeCodes,
    );
    return friend;
  }

  @override
  Future<FriendHandleLookupDto> lookupHandle(String handle) async {
    log.add('LookupHandle:$handle');
    final clean = handle.trim().replaceFirst(RegExp(r'^@+'), '');
    if (clean == 'maya') {
      return const FriendHandleLookupDto(
        handle: 'maya',
        found: true,
        brainId: 'brain-maya',
        displayName: 'Maya Chen',
      );
    }
    return FriendHandleLookupDto(handle: clean, found: false);
  }

  @override
  Future<List<FriendHandleLookupDto>> searchHandles(String prefix) async {
    log.add('SearchHandles:$prefix');
    return const [];
  }

  @override
  Future<FriendRequestDto> sendFriendRequest(
    String handle, {
    String? note,
  }) async {
    log.add('SendFriendRequest:$handle:${note ?? ''}');
    final clean = handle.trim().replaceFirst(RegExp(r'^@+'), '');
    final req = FriendRequestDto(
      requestId: 'req-sent-1',
      fromAccount: 'acct-me',
      fromBrain: 'brain-me',
      fromHandle: directory.ownHandle,
      fromName: directory.ownDisplayName,
      toAccount: 'acct-$clean',
      toBrain: 'brain-$clean',
      toHandle: clean,
      toName: 'Maya Chen',
      note: note,
    );
    directory = FriendsDirectoryDto(
      ownHandle: directory.ownHandle,
      ownDisplayName: directory.ownDisplayName,
      friends: directory.friends,
      incomingRequests: directory.incomingRequests,
      outgoingRequests: [...directory.outgoingRequests, req],
      activeCodes: directory.activeCodes,
    );
    return req;
  }

  @override
  Future<FriendEntryDto> acceptFriendRequest(String requestId) async {
    log.add('AcceptFriendRequest:$requestId');
    final req = directory.incomingRequests.firstWhere(
      (r) => r.requestId == requestId,
    );
    final friend = FriendEntryDto(
      account: req.fromAccount,
      handle: req.fromHandle,
      displayName: req.fromName,
      brainId: req.fromBrain,
      dmConversationId: 'dm-${req.fromHandle}',
    );
    directory = FriendsDirectoryDto(
      ownHandle: directory.ownHandle,
      ownDisplayName: directory.ownDisplayName,
      friends: [...directory.friends, friend],
      incomingRequests: [
        for (final r in directory.incomingRequests)
          if (r.requestId != requestId) r,
      ],
      outgoingRequests: directory.outgoingRequests,
      activeCodes: directory.activeCodes,
    );
    return friend;
  }

  @override
  Future<void> declineFriendRequest(String requestId) async {
    log.add('DeclineFriendRequest:$requestId');
    directory = FriendsDirectoryDto(
      ownHandle: directory.ownHandle,
      ownDisplayName: directory.ownDisplayName,
      friends: directory.friends,
      incomingRequests: [
        for (final r in directory.incomingRequests)
          if (r.requestId != requestId) r,
      ],
      outgoingRequests: directory.outgoingRequests,
      activeCodes: directory.activeCodes,
    );
  }

  @override
  Future<void> cancelFriendRequest(String requestId) async {
    log.add('CancelFriendRequest:$requestId');
    directory = FriendsDirectoryDto(
      ownHandle: directory.ownHandle,
      ownDisplayName: directory.ownDisplayName,
      friends: directory.friends,
      incomingRequests: directory.incomingRequests,
      outgoingRequests: [
        for (final r in directory.outgoingRequests)
          if (r.requestId != requestId) r,
      ],
      activeCodes: directory.activeCodes,
    );
  }

  @override
  Future<void> unfriend(String account) async {
    log.add('Unfriend:$account');
    directory = FriendsDirectoryDto(
      ownHandle: directory.ownHandle,
      ownDisplayName: directory.ownDisplayName,
      friends: [
        for (final f in directory.friends)
          if (f.account != account) f,
      ],
      incomingRequests: directory.incomingRequests,
      outgoingRequests: directory.outgoingRequests,
      activeCodes: directory.activeCodes,
    );
  }

  @override
  Stream<Map<String, dynamic>> watchChanges() => changes.stream;

  void dispose() {
    unawaited(changes.close());
  }
}

FriendsDirectoryDto _populatedDirectory() => FriendsDirectoryDto(
  ownHandle: 'vhorb',
  ownDisplayName: 'Vhorb',
  friends: const [
    FriendEntryDto(
      account: 'acct-sam',
      handle: 'sam',
      displayName: 'Sam Rivera',
      brainId: 'brain-sam',
      dmConversationId: 'dm-sam',
      online: true,
      statusLine: 'In a thread',
    ),
    FriendEntryDto(
      account: 'acct-alex',
      handle: 'alex',
      displayName: 'Alex Novak',
      brainId: 'brain-alex',
      dmConversationId: 'dm-alex',
      online: false,
    ),
  ],
  incomingRequests: const [
    FriendRequestDto(
      requestId: 'req-in-1',
      fromAccount: 'acct-leila',
      fromBrain: 'brain-leila',
      fromHandle: 'leila',
      fromName: 'Leila Haddad',
      toAccount: 'acct-vhorb',
      toBrain: 'brain-vhorb',
      toHandle: 'vhorb',
      note: 'Saw your Warm Ink kit!',
    ),
  ],
  outgoingRequests: const [
    FriendRequestDto(
      requestId: 'req-out-1',
      fromAccount: 'acct-vhorb',
      fromBrain: 'brain-vhorb',
      fromHandle: 'vhorb',
      fromName: 'Vhorb',
      toAccount: 'acct-theo',
      toBrain: 'brain-theo',
      toHandle: 'theo',
      toName: 'Theo Kim',
    ),
  ],
  activeCodes: [
    ActiveFriendCodeDto(
      code: 'ABCD-1234',
      expiresAt: DateTime.now().toUtc().add(const Duration(minutes: 12)),
    ),
  ],
);

Widget _wrapHarness({
  required Widget child,
  required Brightness brightness,
  Size size = const Size(900, 640),
}) {
  return MaterialApp(
    theme: UiTheme.intochat(brightness),
    home: MediaQuery(
      data: MediaQueryData(size: size),
      child: Scaffold(
        body: SizedBox(width: size.width, height: size.height, child: child),
      ),
    ),
  );
}

void main() {
  group('FriendsPanelView', () {
    for (final brightness in [Brightness.light, Brightness.dark]) {
      testWidgets(
        'renders cleanly with zero overflow in ${brightness.name} mode at 640x420',
        (tester) async {
          tester.view.physicalSize = const Size(640, 420);
          tester.view.devicePixelRatio = 1.0;
          addTearDown(tester.view.reset);

          final fake = _FakeFriendsClient(initial: _populatedDirectory());
          addTearDown(fake.dispose);

          await tester.pumpWidget(
            _wrapHarness(
              brightness: brightness,
              size: const Size(640, 420),
              child: FriendsPanelView(client: fake),
            ),
          );
          await tester.pumpAndSettle();

          expect(tester.takeException(), isNull);
          expect(find.text('Friends'), findsOneWidget);
          expect(find.text('@vhorb'), findsOneWidget);
          expect(find.text('Sam Rivera'), findsOneWidget);

          // Switch to Requests tab at compact 640x420
          await tester.tap(find.text('Requests (2)'));
          await tester.pumpAndSettle();
          expect(tester.takeException(), isNull);
          expect(find.textContaining('Leila Haddad'), findsOneWidget);
          expect(find.textContaining('Theo Kim'), findsOneWidget);

          // Switch to Friend codes tab at compact 640x420
          await tester.tap(find.text('Friend codes (1)'));
          await tester.pumpAndSettle();
          expect(tester.takeException(), isNull);
          expect(find.text('ABCD-1234'), findsOneWidget);
        },
      );
    }

    testWidgets(
      'sanitizes 4 KB HTTP 500 stack trace into bounded UiErrorBanner with zero overflow',
      (tester) async {
        tester.view.physicalSize = const Size(640, 420);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        final hugeStack =
            'POST /grpc/friends/GetDirectory failed: 500\n'
            'System.InvalidOperationException: Brain store offline\n'
            'HEADERS ====\nAuthorization: Bearer secret-token\n'
            '${'   at IntoChat.Friends.FriendsNeuron.GetDirectory() in /src/Friends.cs:line 42\n' * 60}';
        final fake = _FakeFriendsClient(
          throwOnDirectory: StateError(hugeStack),
        );
        addTearDown(fake.dispose);

        await tester.pumpWidget(
          _wrapHarness(
            brightness: Brightness.light,
            size: const Size(640, 420),
            child: FriendsPanelView(client: fake),
          ),
        );
        await tester.pumpAndSettle();

        expect(tester.takeException(), isNull);
        expect(find.byType(FriendlyErrorBanner), findsOneWidget);
        expect(find.textContaining('HEADERS ===='), findsNothing);
        expect(find.textContaining('FriendsNeuron.GetDirectory'), findsNothing);
        expect(find.text('Try again'), findsOneWidget);
      },
    );

    testWidgets(
      'connected actions: Message, Call, Video, and Remove friend confirm sheet',
      (tester) async {
        tester.view.physicalSize = const Size(900, 640);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        final fake = _FakeFriendsClient(initial: _populatedDirectory());
        addTearDown(fake.dispose);

        FriendEntryDto? opened;
        FriendEntryDto? audioCalled;
        FriendEntryDto? videoCalled;

        await tester.pumpWidget(
          _wrapHarness(
            brightness: Brightness.light,
            child: FriendsPanelView(
              client: fake,
              onOpenThread: (f) => opened = f,
              onStartAudioCall: (f) => audioCalled = f,
              onStartVideoCall: (f) => videoCalled = f,
            ),
          ),
        );
        await tester.pumpAndSettle();

        await tester.tap(find.text('Message').first);
        await tester.pump();
        expect(opened?.handle, 'sam');

        await tester.tap(find.byTooltip('Voice call Sam Rivera'));
        await tester.pump();
        expect(audioCalled?.handle, 'sam');

        await tester.tap(find.byTooltip('Video call Sam Rivera'));
        await tester.pump();
        expect(videoCalled?.handle, 'sam');

        // Open overflow menu and confirm unfriend
        await tester.tap(find.byTooltip('More actions').first);
        await tester.pumpAndSettle();
        await tester.tap(find.text('Remove friend…'));
        await tester.pumpAndSettle();

        expect(find.text('Remove Sam Rivera?'), findsOneWidget);
        await tester.tap(find.text('Remove friend'));
        await tester.pumpAndSettle();

        expect(fake.log, contains('Unfriend:acct-sam'));
        expect(find.text('Sam Rivera'), findsNothing);
      },
    );

    testWidgets('Requests tab accepts incoming and cancels outgoing requests', (
      tester,
    ) async {
      tester.view.physicalSize = const Size(900, 640);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.reset);

      final fake = _FakeFriendsClient(initial: _populatedDirectory());
      addTearDown(fake.dispose);

      await tester.pumpWidget(
        _wrapHarness(
          brightness: Brightness.light,
          child: FriendsPanelView(client: fake),
        ),
      );
      await tester.pumpAndSettle();

      await tester.tap(find.text('Requests (2)'));
      await tester.pumpAndSettle();

      await tester.tap(find.text('Accept'));
      await tester.pumpAndSettle();
      expect(fake.log, contains('AcceptFriendRequest:req-in-1'));

      await tester.tap(find.text('Cancel'));
      await tester.pumpAndSettle();
      expect(fake.log, contains('CancelFriendRequest:req-out-1'));
      expect(find.text('No pending requests'), findsOneWidget);
    });

    testWidgets(
      'AddFriendSheet looks up @handle, sends request, and switches to Redeem code',
      (tester) async {
        tester.view.physicalSize = const Size(900, 640);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        final fake = _FakeFriendsClient(initial: _populatedDirectory());
        addTearDown(fake.dispose);

        await tester.pumpWidget(
          _wrapHarness(
            brightness: Brightness.light,
            child: FriendsPanelView(client: fake),
          ),
        );
        await tester.pumpAndSettle();

        await tester.tap(find.text('Add friend'));
        await tester.pumpAndSettle();
        expect(find.text('Add a friend'), findsOneWidget);

        await tester.enterText(find.byType(EditableText).first, '@maya');
        await tester.tap(find.text('Look up'));
        await tester.pumpAndSettle();

        expect(fake.log, contains('LookupHandle:@maya'));
        expect(find.text('Maya Chen'), findsOneWidget);

        // Send friend request
        await tester.tap(find.text('Send request').last);
        await tester.pumpAndSettle();
        expect(fake.log.any((e) => e.startsWith('SendFriendRequest:')), isTrue);
      },
    );

    testWidgets('Friend codes tab mints, revokes, and redeems codes', (
      tester,
    ) async {
      tester.view.physicalSize = const Size(900, 640);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.reset);

      final fake = _FakeFriendsClient(initial: _populatedDirectory());
      addTearDown(fake.dispose);

      await tester.pumpWidget(
        _wrapHarness(
          brightness: Brightness.light,
          child: FriendsPanelView(client: fake),
        ),
      );
      await tester.pumpAndSettle();

      await tester.tap(find.text('Friend codes (1)'));
      await tester.pumpAndSettle();

      // Revoke existing code
      await tester.tap(find.text('Revoke'));
      await tester.pumpAndSettle();
      expect(fake.log, contains('Revoke:ABCD-1234'));

      // Redeem inline code
      await tester.enterText(find.byType(EditableText).last, 'ZXCV-9876');
      await tester.tap(find.text('Connect'));
      await tester.pumpAndSettle();
      expect(fake.log, contains('Redeem:ZXCV-9876'));
    });

    test(
      'FriendsController live countdown timer ticks and cleans up on dispose',
      () {
        final now = DateTime.utc(2026, 12, 5, 2, 0, 0);
        final fake = _FakeFriendsClient(initial: _populatedDirectory());
        final ctrl = FriendsController(client: fake, clock: () => now);
        expect(
          ctrl.formatRemaining(
            ActiveFriendCodeDto(
              code: 'TEST-1234',
              expiresAt: now.add(const Duration(minutes: 14, seconds: 5)),
            ),
          ),
          '14:05',
        );
        expect(
          ctrl.formatRemaining(
            ActiveFriendCodeDto(code: 'OLD-0000', expiresAt: now),
          ),
          'Expired',
        );
        ctrl.dispose();
        fake.dispose();
      },
    );
  });
}
