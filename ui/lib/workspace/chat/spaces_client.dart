import 'dart:async';

import '../shared/json_map_reader.dart';
import 'chat_workspace_client.dart';

export 'brain_spaces_client.dart';

enum SpaceChannelKind {
  text,
  feed,
  voiceStage,
  agentOps,
  mediaVault;

  static SpaceChannelKind parse(Object? raw) => raw is int
      ? SpaceChannelKind.values[raw.clamp(0, 4)]
      : switch ('${raw ?? ''}'.trim().toLowerCase().replaceAll('-', '')) {
          'feed' => SpaceChannelKind.feed,
          'voicestage' || 'voice' => SpaceChannelKind.voiceStage,
          'agentops' => SpaceChannelKind.agentOps,
          'mediavault' => SpaceChannelKind.mediaVault,
          _ => SpaceChannelKind.text,
        };
}

enum SpaceRole {
  guest,
  member,
  builder,
  admin,
  owner;

  static SpaceRole parse(Object? raw) => raw is int
      ? SpaceRole.values[raw.clamp(0, 4)]
      : switch ('${raw ?? ''}'.trim().toLowerCase()) {
          'owner' => SpaceRole.owner,
          'admin' => SpaceRole.admin,
          'builder' => SpaceRole.builder,
          'member' => SpaceRole.member,
          _ => SpaceRole.guest,
        };

  String get label => switch (this) {
    SpaceRole.owner => 'Owners',
    SpaceRole.admin => 'Admins',
    SpaceRole.builder => 'Builders & Agents',
    SpaceRole.member => 'Members',
    SpaceRole.guest => 'Guests',
  };
}

final class SpaceCategoryDto {
  const SpaceCategoryDto({
    required this.categoryId,
    required this.title,
    this.order = 0,
    this.collapsed = false,
  });

  factory SpaceCategoryDto.fromJson(Map<String, dynamic> j) => SpaceCategoryDto(
    categoryId: jsonStr(j, 'categoryId'),
    title: jsonStr(j, 'title'),
    order: jsonInt(j, 'order'),
    collapsed: jsonBool(j, 'collapsed'),
  );

  final String categoryId, title;
  final int order;
  final bool collapsed;
}

final class SpaceChannelDto {
  const SpaceChannelDto({
    required this.channelId,
    required this.categoryId,
    required this.name,
    required this.kind,
    required this.backingNeuronKey,
    this.order = 0,
    this.topic,
    this.unreadCount = 0,
    this.activeVoiceCount = 0,
    this.isScreenSharing = false,
  });

  factory SpaceChannelDto.fromJson(Map<String, dynamic> j) => SpaceChannelDto(
    channelId: jsonStr(j, 'channelId'),
    categoryId: jsonStr(j, 'categoryId'),
    name: jsonStr(j, 'name'),
    kind: SpaceChannelKind.parse(pickJson(j, 'kind')),
    backingNeuronKey: jsonStr(j, 'backingNeuronKey'),
    order: jsonInt(j, 'order'),
    topic: jsonStrOrNull(j, 'topic'),
    unreadCount: jsonInt(j, 'unreadCount'),
    activeVoiceCount: jsonInt(j, 'activeVoiceCount'),
    isScreenSharing: jsonBool(j, 'isScreenSharing'),
  );

  final String channelId, categoryId, name, backingNeuronKey;
  final SpaceChannelKind kind;
  final int order, unreadCount, activeVoiceCount;
  final String? topic;
  final bool isScreenSharing;

  String get conversationThreadId =>
      backingNeuronKey.startsWith('conversations/')
      ? backingNeuronKey.substring('conversations/'.length)
      : backingNeuronKey;

  String get postsNeuronKey => backingNeuronKey.startsWith('social.posts/')
      ? backingNeuronKey.substring('social.posts/'.length)
      : backingNeuronKey;
}

final class SpaceMemberDto {
  const SpaceMemberDto({
    required this.account,
    required this.displayName,
    required this.role,
    this.isAgent = false,
    this.avatarUrl,
  });

  factory SpaceMemberDto.fromJson(Map<String, dynamic> j) => SpaceMemberDto(
    account: jsonStr(j, 'account'),
    displayName: jsonStrOrNull(j, 'displayName') ?? jsonStr(j, 'account'),
    role: SpaceRole.parse(pickJson(j, 'role')),
    isAgent: jsonBool(j, 'isAgent'),
    avatarUrl: jsonStrOrNull(j, 'avatarUrl'),
  );

  final String account, displayName;
  final SpaceRole role;
  final bool isAgent;
  final String? avatarUrl;
}

final class SpaceSummaryDto {
  const SpaceSummaryDto({
    required this.spaceId,
    required this.title,
    this.icon = 'sparkles',
    this.accentHex = '#1F5EFF',
    this.hostBrainId = '',
    this.memberCount = 1,
    this.unreadCount = 0,
    this.mentionCount = 0,
    this.hasActiveVoice = false,
  });

  factory SpaceSummaryDto.fromJson(Map<String, dynamic> j) => SpaceSummaryDto(
    spaceId: jsonStr(j, 'spaceId'),
    title: jsonStr(j, 'title'),
    icon: jsonStrOrNull(j, 'icon') ?? 'sparkles',
    accentHex: jsonStrOrNull(j, 'accentHex') ?? '#1F5EFF',
    hostBrainId: jsonStr(j, 'hostBrainId'),
    memberCount: jsonInt(j, 'memberCount', fallback: 1),
    unreadCount: jsonInt(j, 'unreadCount'),
    mentionCount: jsonInt(j, 'mentionCount'),
    hasActiveVoice: jsonBool(j, 'hasActiveVoice'),
  );

  final String spaceId, title, icon, accentHex, hostBrainId;
  final int memberCount, unreadCount, mentionCount;
  final bool hasActiveVoice;
}

final class SpaceSnapshotDto {
  const SpaceSnapshotDto({
    required this.spaceId,
    required this.title,
    this.icon = 'sparkles',
    this.accentHex = '#1F5EFF',
    this.hostBrainId = '',
    this.revision = 0,
    this.categories = const [],
    this.channels = const [],
    this.members = const [],
    this.defaultChannelId,
  });

  factory SpaceSnapshotDto.fromJson(Map<String, dynamic> j) => SpaceSnapshotDto(
    spaceId: jsonStr(j, 'spaceId'),
    title: jsonStr(j, 'title'),
    icon: jsonStrOrNull(j, 'icon') ?? 'sparkles',
    accentHex: jsonStrOrNull(j, 'accentHex') ?? '#1F5EFF',
    hostBrainId: jsonStr(j, 'hostBrainId'),
    revision: jsonInt(j, 'revision'),
    categories: List.unmodifiable([
      for (final c in jsonMapList(j, 'categories'))
        SpaceCategoryDto.fromJson(c),
    ]),
    channels: List.unmodifiable([
      for (final c in jsonMapList(j, 'channels')) SpaceChannelDto.fromJson(c),
    ]),
    members: List.unmodifiable([
      for (final m in jsonMapList(j, 'members')) SpaceMemberDto.fromJson(m),
    ]),
    defaultChannelId: jsonStrOrNull(j, 'defaultChannelId'),
  );

  final String spaceId, title, icon, accentHex, hostBrainId;
  final int revision;
  final List<SpaceCategoryDto> categories;
  final List<SpaceChannelDto> channels;
  final List<SpaceMemberDto> members;
  final String? defaultChannelId;
}

final class CrystallizedThreadSkillDto {
  const CrystallizedThreadSkillDto({
    required this.skillId,
    required this.title,
    required this.summary,
    required this.sourceThreadId,
    required this.casSha256,
    this.sizeBytes = 0,
  });

  factory CrystallizedThreadSkillDto.fromJson(Map<String, dynamic> j) =>
      CrystallizedThreadSkillDto(
        skillId: jsonStr(j, 'skillId'),
        title: jsonStr(j, 'title'),
        summary: jsonStr(j, 'summary'),
        sourceThreadId: jsonStr(j, 'sourceThreadId'),
        casSha256: jsonStr(j, 'casSha256'),
        sizeBytes: jsonInt(j, 'sizeBytes'),
      );

  final String skillId, title, summary, sourceThreadId, casSha256;
  final int sizeBytes;
}

final class SpaceFeedCommentDto {
  const SpaceFeedCommentDto({
    required this.id,
    required this.author,
    required this.text,
    this.at,
  });

  factory SpaceFeedCommentDto.fromJson(Map<String, dynamic> j) =>
      SpaceFeedCommentDto(
        id: jsonStr(j, 'id'),
        author: jsonStr(j, 'author'),
        text: jsonStr(j, 'text'),
        at: jsonDateOrNull(j, 'at'),
      );

  final String id, author, text;
  final DateTime? at;
}

final class SpaceFeedPostDto {
  const SpaceFeedPostDto({
    required this.id,
    required this.author,
    required this.text,
    this.title,
    this.sequence = 0,
    this.createdAt,
    this.reactions = const [],
    this.comments = const [],
    this.embeds = const [],
  });

  factory SpaceFeedPostDto.fromJson(Map<String, dynamic> j) {
    final grouped = <String, List<String>>{};
    for (final r in jsonMapList(j, 'reactions')) {
      final kind = jsonStr(r, 'kind'), acc = jsonStr(r, 'account');
      if (kind.isNotEmpty && acc.isNotEmpty) {
        grouped.putIfAbsent(kind, () => <String>[]).add(acc);
      }
    }
    return SpaceFeedPostDto(
      id: jsonStr(j, 'id'),
      author: jsonStr(j, 'author'),
      text: jsonStr(j, 'text'),
      title: jsonStrOrNull(j, 'title'),
      sequence: jsonInt(j, 'sequence'),
      createdAt: jsonDateOrNull(j, 'createdAt'),
      reactions: [
        for (final e in grouped.entries)
          ChatReactionDto(emoji: e.key, accounts: List.unmodifiable(e.value)),
      ],
      comments: List.unmodifiable([
        for (final c in jsonMapList(j, 'comments'))
          SpaceFeedCommentDto.fromJson(c),
      ]),
      embeds: List.unmodifiable([
        for (final e in jsonMapList(j, 'embeds')) RichEmbedDto.fromJson(e),
      ]),
    );
  }

  final String id, author, text;
  final String? title;
  final int sequence;
  final DateTime? createdAt;
  final List<ChatReactionDto> reactions;
  final List<SpaceFeedCommentDto> comments;
  final List<RichEmbedDto> embeds;
}

abstract interface class SpacesClient {
  Future<List<SpaceSummaryDto>> listSpaces();
  Future<SpaceSnapshotDto> getSpaceSnapshot(String spaceId);
  Future<SpaceSnapshotDto> createSpace(
    String title, {
    String? icon,
    String? accentHex,
  });
  Future<SpaceSnapshotDto> joinByInvite(String inviteUri);
  Future<SpaceChannelDto> createChannel(
    String spaceId,
    String name,
    SpaceChannelKind kind, {
    String? categoryId,
    String? topic,
  });
  Future<String> createInviteUri(
    String spaceId, {
    SpaceRole role = SpaceRole.member,
  });
  Future<CrystallizedThreadSkillDto> crystallizeThreadSkill(
    String spaceId,
    String channelId,
    String title, {
    String? summary,
  });
  Future<List<SpaceFeedPostDto>> getFeedPosts(String postsNeuronKey);
  Future<String> publishFeedPost(
    String postsNeuronKey,
    String text, {
    String? title,
  });
  Future<void> reactFeedPost(
    String postsNeuronKey,
    String postId,
    String emoji,
  );
  Future<String> commentFeedPost(
    String postsNeuronKey,
    String postId,
    String text,
  );
  Stream<Map<String, dynamic>> watchSpaceChanged(String spaceId);
}
