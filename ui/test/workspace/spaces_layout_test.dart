import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_right_drawer.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_client.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_controller.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_window.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/skill_bundle_card.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/slash_command_composer.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/spaces_client.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/spaces_controller.dart';

final class _FakeSpacesClient implements SpacesClient {
  final SpaceSnapshotDto _eng = const SpaceSnapshotDto(
    spaceId: 'core-eng',
    title: 'Core Engineering',
    hostBrainId: 'brain-owner',
    revision: 3,
    categories: [
      SpaceCategoryDto(categoryId: 'general', title: 'General', order: 10),
      SpaceCategoryDto(categoryId: 'voice', title: 'Voice Lounges', order: 30),
    ],
    channels: [
      SpaceChannelDto(
        channelId: 'general',
        categoryId: 'general',
        name: 'general',
        kind: SpaceChannelKind.text,
        backingNeuronKey: 'conversations/space-core-eng-general',
      ),
      SpaceChannelDto(
        channelId: 'announcements',
        categoryId: 'general',
        name: 'announcements',
        kind: SpaceChannelKind.feed,
        backingNeuronKey: 'social.posts/space-core-eng-announcements',
      ),
      SpaceChannelDto(
        channelId: 'agent-ops',
        categoryId: 'general',
        name: 'agent-ops',
        kind: SpaceChannelKind.agentOps,
        backingNeuronKey: 'conversations/space-core-eng-agent-ops',
      ),
      SpaceChannelDto(
        channelId: 'media-vault',
        categoryId: 'general',
        name: 'media-vault',
        kind: SpaceChannelKind.mediaVault,
        backingNeuronKey: 'conversations/space-core-eng-media-vault',
      ),
      SpaceChannelDto(
        channelId: 'pairing-lounge',
        categoryId: 'voice',
        name: 'Pairing Lounge',
        kind: SpaceChannelKind.voiceStage,
        backingNeuronKey: 'calls/space-core-eng-pairing-lounge',
      ),
    ],
    members: [
      SpaceMemberDto(
        account: 'owner',
        displayName: 'Volodymyr',
        role: SpaceRole.owner,
      ),
      SpaceMemberDto(
        account: 'agent:ino',
        displayName: 'Ino',
        role: SpaceRole.builder,
        isAgent: true,
      ),
    ],
  );

  final List<SpaceFeedPostDto> posts = [
    const SpaceFeedPostDto(
      id: 'p-1',
      author: 'owner',
      title: 'v1.0 Spaces Shipped',
      text: 'Native 4-zone IntoChat Spaces are live!',
      embeds: [
        RichEmbedDto(
          kind: RichEmbedKind.skillBundle,
          title: 'Release Guard Playbook',
          subtitle: 'Automated preflight checks',
          targetId: 'skill-release-guard',
          casSha256: 'deadbeef12345678',
        ),
      ],
    ),
  ];

  @override
  Future<List<SpaceSummaryDto>> listSpaces() async => const [
    SpaceSummaryDto(
      spaceId: 'core-eng',
      title: 'Core Engineering',
      hostBrainId: 'brain-owner',
      unreadCount: 2,
      hasActiveVoice: true,
    ),
  ];

  @override
  Future<SpaceSnapshotDto> getSpaceSnapshot(String spaceId) async => _eng;
  @override
  Future<SpaceSnapshotDto> createSpace(
    String title, {
    String? icon,
    String? accentHex,
  }) async => _eng;
  @override
  Future<SpaceSnapshotDto> joinByInvite(String inviteUri) async => _eng;
  @override
  Future<SpaceChannelDto> createChannel(
    String spaceId,
    String name,
    SpaceChannelKind kind, {
    String? categoryId,
    String? topic,
  }) async => _eng.channels.first;
  @override
  Future<String> createInviteUri(
    String spaceId, {
    SpaceRole role = SpaceRole.member,
  }) async => 'intochat://space/v1?space=$spaceId&role=${role.name}';
  @override
  Future<CrystallizedThreadSkillDto> crystallizeThreadSkill(
    String spaceId,
    String channelId,
    String title, {
    String? summary,
  }) async => CrystallizedThreadSkillDto(
    skillId: 'skill-new',
    title: title,
    summary: summary ?? 'Solved workflow',
    sourceThreadId: channelId,
    casSha256: 'cafebabe99887766',
  );
  @override
  Future<List<SpaceFeedPostDto>> getFeedPosts(String postsNeuronKey) async =>
      List.unmodifiable(posts);
  @override
  Future<String> publishFeedPost(
    String postsNeuronKey,
    String text, {
    String? title,
  }) async {
    posts.insert(
      0,
      SpaceFeedPostDto(
        id: 'p-${posts.length + 1}',
        author: 'owner',
        title: title,
        text: text,
      ),
    );
    return posts.first.id;
  }

  @override
  Future<void> reactFeedPost(String k, String postId, String emoji) async {}
  @override
  Future<String> commentFeedPost(String k, String postId, String text) async =>
      'c-1';
  @override
  Stream<Map<String, dynamic>> watchSpaceChanged(String spaceId) =>
      const Stream.empty();
}

BrainSessionController _buildFakeChatSession() => BrainSessionController(
  brainId: 'brain-owner',
  callNeuron: (contract, key, method, args) async => switch (method) {
    'GetShelf' => {
      'activeThreadId': 'main',
      'pinned': [
        {
          'id': 'main',
          'title': 'Ino',
          'kind': 'DirectAssistant',
          'trustPosture': 'OwnerTrusted',
          'isPinned': true,
          'isMain': true,
          'canCall': true,
        },
      ],
    },
    'GetThread' => {
      'summary': {
        'id': args.isNotEmpty ? '${args.first}' : 'main',
        'title': 'general',
        'kind': 'SharedRoom',
        'trustPosture': 'OwnerTrusted',
      },
      'revision': 4,
      'messages': [
        {
          'entryId': 'post:root-1',
          'role': 'user',
          'authorName': 'Volodymyr',
          'text': 'Check the crystallized skill card below!',
          'isSelf': true,
          'threadReplyCount': 1,
          'embeds': [
            {
              'kind': 'SkillBundle',
              'title': 'CAS Merkle Verification',
              'subtitle': 'Seals 100-entry pages into SHA-256 storage',
              'targetId': 'skill-cas-merkle',
              'casSha256': '1122334455667788',
            },
          ],
        },
        {
          'entryId': 'post:reply-1',
          'role': 'assistant',
          'authorName': 'Ino',
          'text': 'Verified with zero warnings.',
          'replyToEntryId': 'post:root-1',
          'threadRootEntryId': 'post:root-1',
        },
      ],
    },
    _ => const <String, dynamic>{},
  },
);

void main() {
  testWidgets(
    '4-zone Spaces layout switches cleanly from My Brain to Feed, Voice Dock, Skill Cards, and Right Drawer',
    (tester) async {
      await tester.binding.setSurfaceSize(const Size(1440, 900));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      final session = _buildFakeChatSession();
      addTearDown(session.dispose);
      final chatCtrl = ChatWorkspaceController(
        client: BrainChatWorkspaceClient(session: session),
        enablePresenceHeartbeat: false,
      );
      addTearDown(chatCtrl.dispose);
      final spacesCtrl = SpacesController(
        client: _FakeSpacesClient(),
        onSelectConversationThread: chatCtrl.selectThread,
      );
      addTearDown(spacesCtrl.dispose);

      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.light('intochat'),
          home: Scaffold(
            body: ChatWorkspaceWindow(
              controller: chatCtrl,
              spacesController: spacesCtrl,
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      // Zone 1 SpaceRail starts in My Brain mode preserving @Ino / DMs
      expect(find.byKey(const ValueKey('space-rail')), findsOneWidget);
      expect(find.byKey(const ValueKey('space-rail-my-brain')), findsOneWidget);
      expect(find.text('Ino'), findsWidgets);

      // Select Core Engineering Space -> switches to 4-zone Spaces layout
      await tester.tap(find.byKey(const ValueKey('space-rail-item:core-eng')));
      await tester.pumpAndSettle();
      expect(
        find.byKey(const ValueKey('space-channel-sidebar')),
        findsOneWidget,
      );
      expect(find.text('Pairing Lounge'), findsOneWidget);

      // Verify inline SkillBundleCard renders & 1-click Install transitions to Installed
      expect(find.byType(SkillBundleCard), findsOneWidget);
      expect(find.text('Install Skill'), findsOneWidget);
      await tester.tap(
        find.byKey(const ValueKey('install-skill-cta:skill-cas-merkle')),
      );
      await tester.pumpAndSettle();
      expect(find.text('Installed'), findsOneWidget);

      // Switch to 📢 announcements (IPosts FeedChannelView) & publish a post
      await tester.tap(
        find.byKey(const ValueKey('space-channel:announcements')),
      );
      await tester.pumpAndSettle();
      expect(
        find.byKey(const ValueKey('space-feed-channel-view')),
        findsOneWidget,
      );
      expect(find.text('v1.0 Spaces Shipped'), findsOneWidget);

      // Join 🔊 Pairing Lounge -> persistent Discord-style VoiceDockBar appears at bottom
      await tester.tap(
        find.byKey(const ValueKey('space-channel:pairing-lounge')),
      );
      await tester.pumpAndSettle();
      expect(
        find.byKey(const ValueKey('space-voice-dock-bar')),
        findsOneWidget,
      );

      // Switch back to #general while VoiceDockBar stays docked; toggle mute & screen share
      await tester.tap(find.byKey(const ValueKey('space-channel:general')));
      await tester.pumpAndSettle();
      expect(
        find.byKey(const ValueKey('space-voice-dock-bar')),
        findsOneWidget,
      );
      await tester.tap(find.byKey(const ValueKey('voice-dock-mute-btn')));
      await tester.tap(find.byKey(const ValueKey('voice-dock-screen-btn')));
      await tester.pumpAndSettle();
      expect(spacesCtrl.voiceLounge?.muted, isTrue);
      expect(spacesCtrl.voiceLounge?.screenSharing60Fps, isTrue);

      // Open 320px Zone 4 ChatRightDrawer via sub-thread reply pill & inspect tabs
      await tester.tap(
        find.byKey(const ValueKey('open-sub-thread:post:root-1')),
      );
      await tester.pumpAndSettle();
      expect(find.byType(ChatRightDrawer), findsOneWidget);
      expect(
        find.descendant(
          of: find.byType(ChatRightDrawer),
          matching: find.text('1 reply'),
        ),
        findsOneWidget,
      );

      await tester.tap(find.byKey(const ValueKey('right-drawer-tab-members')));
      await tester.pumpAndSettle();
      expect(find.text('OWNERS'), findsOneWidget);
      expect(find.text('BUILDERS & AGENTS'), findsOneWidget);

      // Disconnect voice lounge -> VoiceDockBar disappears
      await tester.tap(find.byKey(const ValueKey('voice-dock-disconnect-btn')));
      await tester.pumpAndSettle();
      expect(find.byKey(const ValueKey('space-voice-dock-bar')), findsNothing);
    },
  );

  test('SlashCommandComposerOverlay resolves /commands and @mentions', () {
    final slash = SlashCommandComposerOverlay.resolveSuggestions('/cr');
    expect(slash.map((s) => s.title), contains('/crystallize'));
    final m = SlashCommandComposerOverlay.resolveSuggestions('Ping @bu');
    expect(m.map((s) => s.title), contains('@builder'));
  });
}
