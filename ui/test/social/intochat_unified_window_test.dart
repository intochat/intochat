import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/src/social/intochat_unified_window.dart';
import 'package:intochat_os_flutter_shell/src/social/profile_view_model.dart';
import 'package:intochat_os_flutter_shell/src/social/social_models.dart';
import 'package:intochat_os_flutter_shell/src/theme/ui_theme.dart';

class _FakeSocialRepository implements SocialRepository {
  final List<LivingPost> _posts = [
    LivingPost(
      id: 'p1',
      authorHandle: '@vitalii',
      payload: const LivingAppPayload(
        caption: 'Focus Timer script',
        appId: 'app.pomodoro',
        title: 'Pomodoro Focus',
      ),
      createdAt: DateTime(2026, 12, 4),
    ),
  ];

  @override
  Future<SocialProfile> loadProfile() async => const SocialProfile(
        handle: 'vitalii',
        displayName: 'Vitalii',
        bio: 'Building IntoChat OS',
      );

  @override
  Future<List<LivingPost>> loadFeed() async => List.of(_posts);

  @override
  Future<List<UnifiedContact>> loadContacts() async => const [
        UnifiedContact(
          handle: '@ino',
          displayName: 'Ino',
          kind: ContactKind.builtInAgent,
          online: true,
        ),
        UnifiedContact(
          handle: '@alice',
          displayName: 'Alice',
          kind: ContactKind.humanFriend,
          online: true,
        ),
      ];

  @override
  Future<LivingPost> publishNote(String markdown) async {
    final post = LivingPost(
      id: 'p-${_posts.length + 1}',
      authorHandle: '@vitalii',
      payload: NotePayload(markdown: markdown),
      createdAt: DateTime(2026, 12, 4),
    );
    _posts.insert(0, post);
    return post;
  }

  @override
  Future<LivingPost> publishLivingApp({
    required String caption,
    required String appId,
    required String title,
    String? forkedFrom,
  }) async {
    final post = LivingPost(
      id: 'app-${_posts.length + 1}',
      authorHandle: '@vitalii',
      payload: LivingAppPayload(
        caption: caption,
        appId: appId,
        title: title,
        forkedFrom: forkedFrom,
      ),
      createdAt: DateTime(2026, 12, 4),
    );
    _posts.insert(0, post);
    return post;
  }

  @override
  Future<void> sendFriendRequest(String handle, {String note = ''}) async {}

  @override
  Future<String> mintFriendCode() async => 'INTO-1234-ABCD';
}

void main() {
  testWidgets('IntoChatUnifiedWindow switches sections, publishes posts, and mints friend codes', (tester) async {
    final vm = ProfileViewModel(_FakeSocialRepository());
    await vm.loadAll();

    await tester.pumpWidget(
      MaterialApp(
        theme: UiTheme.dark('warm-paper'),
        home: Scaffold(
          body: IntoChatUnifiedWindow(viewModel: vm),
        ),
      ),
    );

    // Profile & Living App post rendered + 1-click Fork
    expect(find.text('Vitalii'), findsOneWidget);
    expect(find.text('Pomodoro Focus'), findsOneWidget);
    await tester.tap(find.text('Fork'));
    await tester.pumpAndSettle();
    expect(find.text('Pomodoro Focus (Remix)'), findsOneWidget);

    // Publish a new X-style note
    await tester.enterText(find.byType(TextField), 'Hello IntoChat OS!');
    await tester.tap(find.text('Post'));
    await tester.pumpAndSettle();
    expect(find.text('Hello IntoChat OS!'), findsOneWidget);

    // Switch to Friends section (0ms local state) & mint 15-min code
    await tester.tap(find.text('Friends').first);
    await tester.pumpAndSettle();
    expect(find.text('Alice (@alice)'), findsOneWidget);

    await tester.tap(find.text('15-min Code'));
    await tester.pumpAndSettle();
    expect(find.text('15-min Friend Code: INTO-1234-ABCD'), findsOneWidget);
  });
}
