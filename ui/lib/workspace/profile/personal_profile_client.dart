import 'dart:async';

import '../../src/composition/brain_session_controller.dart';
import '../shared/json_map_reader.dart';

final class PersonalProfileDto {
  const PersonalProfileDto({
    this.handle = 'user',
    this.displayName = '',
    this.bio = '',
    this.avatarUrl = '',
    this.pinnedApps = const [],
  });

  factory PersonalProfileDto.fromJson(Map<String, dynamic> json) =>
      PersonalProfileDto(
        handle: jsonStr(json, 'handle').replaceFirst(RegExp(r'^@+'), ''),
        displayName: jsonStr(json, 'displayName'),
        bio: jsonStr(json, 'bio', trim: false).trim(),
        avatarUrl: jsonStr(json, 'avatarUrl'),
        pinnedApps: List.unmodifiable(jsonStringList(json, 'pinnedApps')),
      );

  final String handle;
  final String displayName;
  final String bio;
  final String avatarUrl;
  final List<String> pinnedApps;
}

final class SocialPostReactionDto {
  const SocialPostReactionDto({
    required this.account,
    required this.kind,
    this.at,
  });

  factory SocialPostReactionDto.fromJson(Map<String, dynamic> json) =>
      SocialPostReactionDto(
        account: jsonStr(json, 'account'),
        kind: jsonStr(json, 'kind'),
        at: jsonDateOrNull(json, 'at'),
      );

  final String account;
  final String kind;
  final DateTime? at;
}

final class SocialPostCommentDto {
  const SocialPostCommentDto({
    required this.id,
    required this.author,
    required this.text,
    this.at,
  });

  factory SocialPostCommentDto.fromJson(Map<String, dynamic> json) =>
      SocialPostCommentDto(
        id: jsonStr(json, 'id'),
        author: jsonStr(json, 'author'),
        text: jsonStr(json, 'text', trim: false).trim(),
        at: jsonDateOrNull(json, 'at'),
      );

  final String id;
  final String author;
  final String text;
  final DateTime? at;
}

enum SocialPostVisibility {
  friends('friends', 'Friends'),
  public('public', 'Public'),
  onlyMe('only', 'Only me');

  const SocialPostVisibility(this.wireKind, this.label);
  final String wireKind;
  final String label;

  static SocialPostVisibility fromJson(Object? rawAudience) {
    if (rawAudience is Map) {
      final kind = jsonStr(
        Map<String, dynamic>.from(rawAudience),
        'kind',
      ).toLowerCase();
      return switch (kind) {
        'public' => SocialPostVisibility.public,
        'only' => SocialPostVisibility.onlyMe,
        _ => SocialPostVisibility.friends,
      };
    }
    return SocialPostVisibility.friends;
  }

  Map<String, Object?> toWireJson() => switch (this) {
    SocialPostVisibility.public => const {'kind': 'public'},
    SocialPostVisibility.friends => const {'kind': 'friends'},
    SocialPostVisibility.onlyMe => const {
      'kind': 'only',
      'accounts': <Object>[],
    },
  };
}

final class SocialPostDto {
  const SocialPostDto({
    required this.id,
    required this.author,
    required this.text,
    this.title,
    this.authorBrainId,
    this.authorDisplayName,
    this.visibility = SocialPostVisibility.friends,
    this.reactions = const [],
    this.comments = const [],
    this.sequence = 0,
    this.createdAt,
  });

  factory SocialPostDto.fromJson(
    Map<String, dynamic> json, {
    String? authorBrainId,
    String? authorDisplayName,
  }) => SocialPostDto(
    id: jsonStr(json, 'id'),
    author: jsonStr(json, 'author'),
    text: jsonStr(json, 'text', trim: false).trim(),
    title: jsonStrOrNull(json, 'title'),
    authorBrainId: authorBrainId,
    authorDisplayName: authorDisplayName,
    visibility: SocialPostVisibility.fromJson(pickJson(json, 'audience')),
    reactions: List.unmodifiable([
      for (final r in jsonMapList(json, 'reactions'))
        SocialPostReactionDto.fromJson(r),
    ]),
    comments: List.unmodifiable([
      for (final c in jsonMapList(json, 'comments'))
        SocialPostCommentDto.fromJson(c),
    ]),
    sequence: jsonInt(json, 'sequence'),
    createdAt: jsonDateOrNull(json, 'createdAt'),
  );

  final String id;
  final String author;
  final String text;
  final String? title;
  final String? authorBrainId;
  final String? authorDisplayName;
  final SocialPostVisibility visibility;
  final List<SocialPostReactionDto> reactions;
  final List<SocialPostCommentDto> comments;
  final int sequence;
  final DateTime? createdAt;
}

abstract interface class PersonalProfileClient {
  Future<PersonalProfileDto> readProfile();
  Future<PersonalProfileDto> updateProfile({
    required String handle,
    required String displayName,
    required String bio,
    required String avatarUrl,
    List<String> pinnedApps = const [],
  });
  Future<List<SocialPostDto>> listOwnPosts();
  Future<List<SocialPostDto>> listFriendPosts({
    required String friendBrainId,
    String? friendDisplayName,
  });
  Future<String> publishPost({
    required String text,
    String? title,
    SocialPostVisibility visibility = SocialPostVisibility.friends,
  });
  Future<void> reactToPost({
    required String postId,
    required String reaction,
    String? targetBrainId,
  });
  Future<String> commentOnPost({
    required String postId,
    required String text,
    String? targetBrainId,
  });
}

final class BrainPersonalProfileClient implements PersonalProfileClient {
  BrainPersonalProfileClient({required this.session});

  static const String profileContract = 'os.profile';
  static const String profileKey = 'profile';
  static const String postsContract = 'social.posts';
  static const String postsKey = 'default';

  final BrainSessionController session;

  Future<Map<String, dynamic>?> _callProfile(
    String method, [
    List<Object?> args = const [],
  ]) => session.callNeuron(profileContract, profileKey, method, args);

  Future<Map<String, dynamic>?> _callPosts(
    String? targetBrainId,
    String method, [
    List<Object?> args = const [],
  ]) {
    final clean = targetBrainId?.trim();
    final key = (clean == null || clean.isEmpty || clean == session.brainId)
        ? postsKey
        : '$clean/$postsContract/$postsKey';
    return session.callNeuron(postsContract, key, method, args);
  }

  @override
  Future<PersonalProfileDto> readProfile() async {
    final raw = await _callProfile('Read');
    return raw == null
        ? const PersonalProfileDto()
        : PersonalProfileDto.fromJson(unwrapJsonPayload(raw));
  }

  @override
  Future<PersonalProfileDto> updateProfile({
    required String handle,
    required String displayName,
    required String bio,
    required String avatarUrl,
    List<String> pinnedApps = const [],
  }) async {
    final raw = await _callProfile('UpdateProfile', [
      handle.trim().replaceFirst(RegExp(r'^@+'), ''),
      displayName.trim(),
      bio.trim(),
      pinnedApps,
      avatarUrl.trim(),
    ]);
    if (displayName.trim().isNotEmpty) {
      try {
        final settings = await session.callNeuron(
          'IntoChat.OS.Modules.Apps.IUserSettings',
          'settings',
          'Read',
          const [],
        );
        final map = unwrapJsonPayload(settings);
        final theme = jsonStrOrNull(map, 'theme') ?? 'dark';
        final defaultModel = jsonStr(map, 'defaultModel');
        await session.callNeuron(
          'IntoChat.OS.Modules.Apps.IUserSettings',
          'settings',
          'SetProfile',
          [displayName.trim(), theme, defaultModel],
        );
      } catch (_) {}
    }
    return raw == null
        ? PersonalProfileDto(
            handle: handle.trim().replaceFirst(RegExp(r'^@+'), ''),
            displayName: displayName.trim(),
            bio: bio.trim(),
            avatarUrl: avatarUrl.trim(),
            pinnedApps: pinnedApps,
          )
        : PersonalProfileDto.fromJson(unwrapJsonPayload(raw));
  }

  @override
  Future<List<SocialPostDto>> listOwnPosts() async {
    final raw = await _callPosts(null, 'Since', const [0]);
    if (raw == null) return const [];
    final unwrapped = unwrapJsonPayload(raw);
    final items = jsonMapList(unwrapped, 'posts');
    final parsed = [
      for (final item in items)
        SocialPostDto.fromJson(item, authorBrainId: session.brainId),
    ];
    parsed.sort((a, b) => b.sequence.compareTo(a.sequence));
    return parsed;
  }

  @override
  Future<List<SocialPostDto>> listFriendPosts({
    required String friendBrainId,
    String? friendDisplayName,
  }) async {
    final cleanBrain = friendBrainId.trim();
    if (cleanBrain.isEmpty) return const [];
    final raw = await _callPosts(cleanBrain, 'Since', const [0]);
    if (raw == null) return const [];
    final unwrapped = unwrapJsonPayload(raw);
    final items = jsonMapList(unwrapped, 'posts');
    final parsed = [
      for (final item in items)
        SocialPostDto.fromJson(
          item,
          authorBrainId: cleanBrain,
          authorDisplayName: friendDisplayName,
        ),
    ];
    parsed.sort((a, b) => b.sequence.compareTo(a.sequence));
    return parsed;
  }

  @override
  Future<String> publishPost({
    required String text,
    String? title,
    SocialPostVisibility visibility = SocialPostVisibility.friends,
  }) async {
    final cleanTitle = title?.trim();
    final draft = <String, Object?>{
      'text': text.trim(),
      'audienceAccounts': const <String>[],
      if (cleanTitle != null && cleanTitle.isNotEmpty) 'title': cleanTitle,
      'audience': visibility.toWireJson(),
    };
    final raw = await _callPosts(null, 'Publish', [draft]);
    return unwrapJsonString(raw?['value'] ?? raw) ?? '';
  }

  @override
  Future<void> reactToPost({
    required String postId,
    required String reaction,
    String? targetBrainId,
  }) async {
    await _callPosts(targetBrainId, 'React', [postId.trim(), reaction.trim()]);
  }

  @override
  Future<String> commentOnPost({
    required String postId,
    required String text,
    String? targetBrainId,
  }) async {
    final raw = await _callPosts(targetBrainId, 'Comment', [
      postId.trim(),
      text.trim(),
    ]);
    return unwrapJsonString(raw?['value'] ?? raw) ?? '';
  }
}
