import '../core/neuron_method_caller.dart';
import 'profile_view_model.dart';
import 'social_models.dart';

/// Live [SocialRepository] backed by IntoChat OS neurons (`os.profile`,
/// `social.posts`, `roster`, `friends.links`) via [NeuronMethodCaller].
class NeuronSocialRepository implements SocialRepository {
  NeuronSocialRepository({required this.callNeuron});

  final NeuronMethodCaller callNeuron;

  @override
  Future<SocialProfile> loadProfile() async {
    try {
      final raw = await callNeuron('os.profile', 'profile', 'Read', const []);
      if (raw != null) {
        return SocialProfile(
          handle: (raw['handle'] as String?) ?? 'user',
          displayName: (raw['displayName'] as String?) ??
              (raw['handle'] as String?) ??
              'User',
          bio: (raw['bio'] as String?) ?? '',
          avatarUrl: (raw['avatarUrl'] as String?) ?? '',
        );
      }
    } catch (_) {
      // Fallback to default profile when neuron is not yet hydrated.
    }
    return const SocialProfile(
      handle: 'user',
      displayName: 'User',
      bio: 'Personal AI brain, friends, and living mini-apps.',
    );
  }

  @override
  Future<List<LivingPost>> loadFeed() async {
    try {
      final raw = await callNeuron('social.posts', 'default', 'Since', const [0]);
      final items = raw?['posts'];
      if (items is List) {
        return items.whereType<Map<String, dynamic>>().map(_parsePost).toList();
      }
    } catch (_) {
      // Empty feed fallback.
    }
    return const [];
  }

  @override
  Future<List<UnifiedContact>> loadContacts() async {
    try {
      final raw = await callNeuron('roster', 'default', 'List', const []);
      final items = raw?['items'] ?? raw?['contacts'];
      if (items is List) {
        return items.whereType<Map<String, dynamic>>().map(_parseContact).toList();
      }
    } catch (_) {
      // Default built-in @ino fallback.
    }
    return const [
      UnifiedContact(
        handle: '@ino',
        displayName: 'Ino',
        kind: ContactKind.builtInAgent,
        online: true,
        statusLine: 'ready',
      ),
    ];
  }

  @override
  Future<LivingPost> publishNote(String markdown) async {
    String postId = 'local-${DateTime.now().millisecondsSinceEpoch}';
    try {
      final raw = await callNeuron('social.posts', 'default', 'Publish', [
        {'text': markdown, 'audienceAccounts': const <String>[]},
      ]);
      if (raw?['value'] is String) {
        postId = raw!['value'] as String;
      }
    } catch (_) {
      // Optimistic local echo if offline.
    }
    return LivingPost(
      id: postId,
      authorHandle: '@me',
      payload: NotePayload(markdown: markdown),
      createdAt: DateTime.now(),
    );
  }

  @override
  Future<LivingPost> publishLivingApp({
    required String caption,
    required String appId,
    required String title,
    String? forkedFrom,
  }) async {
    String postId = 'app-${DateTime.now().millisecondsSinceEpoch}';
    try {
      final raw = await callNeuron('social.posts', 'default', 'Publish', [
        {
          'text': caption,
          'title': title,
          'audienceAccounts': const <String>[],
          'sharedApp': {'appId': appId, 'title': title, 'files': const <Object>[]},
          'forkedFrom': ?forkedFrom,
        },
      ]);
      if (raw?['value'] is String) postId = raw!['value'] as String;
    } catch (_) {
      // Optimistic local echo if offline.
    }
    return LivingPost(
      id: postId,
      authorHandle: '@me',
      payload: LivingAppPayload(
        caption: caption,
        appId: appId,
        title: title,
        forkedFrom: forkedFrom,
      ),
      createdAt: DateTime.now(),
    );
  }

  @override
  Future<void> sendFriendRequest(String handle, {String note = ''}) async {
    await callNeuron('friends.links', 'friends', 'SendRequest', [handle, note]);
  }

  @override
  Future<String> mintFriendCode() async {
    try {
      final raw = await callNeuron('friends.links', 'friends', 'MintShortCode', const []);
      final value = raw?['value'] ?? raw?['code'];
      if (value is String && value.isNotEmpty) return value;
    } catch (_) {
      // Fallback placeholder if offline.
    }
    return 'OFFLINE-CODE';
  }

  LivingPost _parsePost(Map<String, dynamic> map) {
    final text = (map['text'] as String?) ?? '';
    final sharedApp = map['sharedApp'];
    final PostPayload payload = sharedApp is Map<String, dynamic>
        ? LivingAppPayload(
            caption: text,
            appId: (sharedApp['appId'] as String?) ?? '',
            title: (map['title'] as String?) ?? (sharedApp['title'] as String?) ?? 'Living App',
            forkedFrom: map['forkedFrom'] as String?,
          )
        : NotePayload(markdown: text);

    return LivingPost(
      id: (map['id'] as String?) ?? '',
      authorHandle: (map['author'] as String?) ?? '@user',
      payload: payload,
      createdAt: DateTime.tryParse((map['createdAt'] as String?) ?? '') ?? DateTime.now(),
      reactionCount: (map['reactions'] is List) ? (map['reactions'] as List).length : 0,
      commentCount: (map['comments'] is List) ? (map['comments'] as List).length : 0,
    );
  }

  UnifiedContact _parseContact(Map<String, dynamic> map) {
    final kindRaw = (map['kind'] as String?)?.toLowerCase() ?? '';
    final kind = switch (kindRaw) {
      'builtinagent' => ContactKind.builtInAgent,
      'specialistagent' => ContactKind.specialistAgent,
      _ => ContactKind.humanFriend,
    };
    return UnifiedContact(
      handle: (map['handle'] as String?) ?? '',
      displayName: (map['displayName'] as String?) ?? (map['handle'] as String?) ?? '',
      kind: kind,
      online: (map['status'] as String?) == 'online' || (map['status'] as String?) == 'ready',
      statusLine: (map['status'] as String?) ?? '',
    );
  }
}
