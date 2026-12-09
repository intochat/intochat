import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/workspace/friends/friends_client.dart';
import 'package:intochat_os_flutter_shell/workspace/profile/personal_profile_client.dart';
import 'package:intochat_os_flutter_shell/workspace/profile/personal_profile_sheet.dart';

final class _FakePersonalProfileClient implements PersonalProfileClient {
  PersonalProfileDto profile = const PersonalProfileDto(
    handle: 'vhorb',
    displayName: 'Volodymyr',
    bio: 'Building IntoChat OS',
    avatarUrl: '',
  );
  final List<SocialPostDto> posts = [
    SocialPostDto(
      id: 'post-1',
      author: 'vhorb',
      title: 'Hello Brain',
      text: 'First decentralized post!',
      sequence: 1,
      createdAt: DateTime.utc(2026, 12, 8),
    ),
  ];

  @override
  Future<PersonalProfileDto> readProfile() async => profile;

  @override
  Future<PersonalProfileDto> updateProfile({
    required String handle,
    required String displayName,
    required String bio,
    required String avatarUrl,
    List<String> pinnedApps = const [],
  }) async {
    profile = PersonalProfileDto(
      handle: handle,
      displayName: displayName,
      bio: bio,
      avatarUrl: avatarUrl,
      pinnedApps: pinnedApps,
    );
    return profile;
  }

  @override
  Future<List<SocialPostDto>> listOwnPosts() async => List.of(posts);

  @override
  Future<List<SocialPostDto>> listFriendPosts({
    required String friendBrainId,
    String? friendDisplayName,
  }) async => const [];

  @override
  Future<String> publishPost({
    required String text,
    String? title,
    SocialPostVisibility visibility = SocialPostVisibility.friends,
  }) async {
    final id = 'post-${posts.length + 1}';
    posts.insert(
      0,
      SocialPostDto(
        id: id,
        author: profile.handle,
        title: title,
        text: text,
        visibility: visibility,
        sequence: posts.length + 1,
        createdAt: DateTime.now().toUtc(),
      ),
    );
    return id;
  }

  @override
  Future<void> reactToPost({
    required String postId,
    required String reaction,
    String? targetBrainId,
  }) async {}

  @override
  Future<String> commentOnPost({
    required String postId,
    required String text,
    String? targetBrainId,
  }) async => 'c-1';
}

final class _FakeFriendsClient implements FriendsClient {
  @override
  Future<FriendsDirectoryDto> getDirectory() async => const FriendsDirectoryDto(
    ownHandle: 'vhorb',
    ownDisplayName: 'Volodymyr',
    friends: [
      FriendEntryDto(
        account: 'alice',
        brainId: 'alice-brain',
        handle: 'alice',
        displayName: 'Alice Wonderland',
      ),
    ],
  );

  @override
  Future<ActiveFriendCodeDto> mintShortCode() async =>
      const ActiveFriendCodeDto(code: 'ABCD-1234-EFGH');
  @override
  Future<void> revokeCode(String code) async {}
  @override
  Future<FriendEntryDto> redeemCode(String code) async =>
      const FriendEntryDto(account: 'a', handle: 'a', displayName: 'A');
  @override
  Future<FriendHandleLookupDto> lookupHandle(String handle) async =>
      FriendHandleLookupDto(handle: handle, found: false);
  @override
  Future<List<FriendHandleLookupDto>> searchHandles(String prefix) async =>
      const [];
  @override
  Future<FriendRequestDto> sendFriendRequest(
    String handle, {
    String? note,
  }) async => const FriendRequestDto(
    requestId: 'r1',
    fromAccount: 'vhorb',
    fromBrain: 'owner',
    fromHandle: 'vhorb',
    fromName: 'Volodymyr',
    toAccount: 'b',
    toBrain: 'b',
    toHandle: 'b',
  );
  @override
  Future<FriendEntryDto> acceptFriendRequest(String requestId) async =>
      const FriendEntryDto(account: 'a', handle: 'a', displayName: 'A');
  @override
  Future<void> declineFriendRequest(String requestId) async {}
  @override
  Future<void> cancelFriendRequest(String requestId) async {}
  @override
  Future<void> unfriend(String account) async {}
  @override
  Stream<Map<String, dynamic>> watchChanges() => const Stream.empty();
}

void main() {
  testWidgets(
    'PersonalProfileSheet displays & saves profile, shows friends, and publishes posts',
    (tester) async {
      final profileClient = _FakePersonalProfileClient();
      final friendsClient = _FakeFriendsClient();
      PersonalProfileDto? updatedCallback;

      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.light('warm-paper'),
          home: Scaffold(
            body: Center(
              child: PersonalProfileSheet(
                profileClient: profileClient,
                friendsClient: friendsClient,
                onProfileUpdated: (p) => updatedCallback = p,
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Volodymyr'), findsWidgets);
      expect(find.text('Friends (1)'), findsOneWidget);
      expect(find.text('Posts (1)'), findsOneWidget);

      await tester.enterText(
        find.byKey(const ValueKey('personal-profile-name-input')),
        'Volodymyr Horban',
      );
      await tester.tap(find.byKey(const ValueKey('personal-profile-save-btn')));
      await tester.pumpAndSettle();

      expect(updatedCallback?.displayName, 'Volodymyr Horban');
      expect(profileClient.profile.displayName, 'Volodymyr Horban');

      // Switch to Friends tab
      await tester.tap(
        find.byKey(const ValueKey('personal-profile-tab-friends')),
      );
      await tester.pumpAndSettle();
      expect(find.text('Alice Wonderland'), findsOneWidget);

      // Switch to Posts tab & publish a new post
      await tester.tap(
        find.byKey(const ValueKey('personal-profile-tab-posts')),
      );
      await tester.pumpAndSettle();
      expect(find.text('First decentralized post!'), findsOneWidget);

      await tester.enterText(
        find.byKey(const ValueKey('personal-profile-post-text-input')),
        'Shipping live streaming & profiles!',
      );
      await tester.pump();
      await tester.tap(
        find.byKey(const ValueKey('personal-profile-publish-post-btn')),
      );
      await tester.pumpAndSettle();

      expect(find.text('Shipping live streaming & profiles!'), findsOneWidget);
      expect(find.text('Posts (2)'), findsOneWidget);
    },
  );
}
