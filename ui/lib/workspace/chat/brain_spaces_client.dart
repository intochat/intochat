import 'dart:async';

import '../../src/composition/brain_session_controller.dart';
import '../shared/json_map_reader.dart';
import 'spaces_client.dart';

final class BrainSpacesClient implements SpacesClient {
  const BrainSpacesClient({required this.session});
  final BrainSessionController session;

  Future<Map<String, dynamic>?> _rpc(
    String c,
    String k,
    String m,
    List<Object?> a,
  ) => session.callNeuron(c, k.trim(), m, a);

  @override
  Future<List<SpaceSummaryDto>> listSpaces() async {
    final raw = await _rpc('spaces.directory', 'default', 'ListSpaces', []);
    final items = raw == null ? null : (pickJson(raw, 'value') ?? raw);
    return items is List
        ? [
            for (final i in items)
              if (i is Map)
                SpaceSummaryDto.fromJson(Map<String, dynamic>.from(i)),
          ]
        : const [];
  }

  @override
  Future<SpaceSnapshotDto> getSpaceSnapshot(String id) async =>
      SpaceSnapshotDto.fromJson(
        unwrapJsonPayload(await _rpc('spaces', id, 'GetSnapshot', [])),
      );

  @override
  Future<SpaceSnapshotDto> createSpace(
    String t, {
    String? icon,
    String? accentHex,
  }) async => SpaceSnapshotDto.fromJson(
    unwrapJsonPayload(
      await _rpc('spaces.directory', 'default', 'CreateSpace', [
        t.trim(),
        null,
        icon,
        accentHex,
      ]),
    ),
  );

  @override
  Future<SpaceSnapshotDto> joinByInvite(String uri) async =>
      SpaceSnapshotDto.fromJson(
        unwrapJsonPayload(
          await _rpc('spaces.directory', 'default', 'JoinByInvite', [
            uri.trim(),
            null,
          ]),
        ),
      );

  @override
  Future<SpaceChannelDto> createChannel(
    String s,
    String n,
    SpaceChannelKind k, {
    String? categoryId,
    String? topic,
  }) async => SpaceChannelDto.fromJson(
    unwrapJsonPayload(
      await _rpc('spaces', s, 'CreateChannel', [
        n.trim(),
        k.index,
        categoryId,
        topic,
      ]),
    ),
  );

  @override
  Future<String> createInviteUri(
    String s, {
    SpaceRole role = SpaceRole.member,
  }) async =>
      unwrapJsonString(
        await _rpc('spaces', s, 'CreateInviteUri', [role.index, null]),
      ) ??
      '';

  @override
  Future<CrystallizedThreadSkillDto> crystallizeThreadSkill(
    String s,
    String c,
    String t, {
    String? summary,
  }) async => CrystallizedThreadSkillDto.fromJson(
    unwrapJsonPayload(
      await _rpc('spaces', s, 'CrystallizeThreadSkill', [
        c.trim(),
        t.trim(),
        summary,
      ]),
    ),
  );

  @override
  Future<List<SpaceFeedPostDto>> getFeedPosts(String k) async {
    final raw = await _rpc('social.posts', k, 'Since', [0]);
    return raw == null
        ? const []
        : [
            for (final p in jsonMapList(unwrapJsonPayload(raw), 'posts'))
              SpaceFeedPostDto.fromJson(p),
          ];
  }

  @override
  Future<String> publishFeedPost(String k, String t, {String? title}) async =>
      unwrapJsonString(
        await _rpc('social.posts', k, 'Publish', [
          <String, dynamic>{
            'text': t.trim(),
            'audienceAccounts': const <String>[],
            if (title != null && title.trim().isNotEmpty) 'title': title.trim(),
          },
        ]),
      ) ??
      '';

  @override
  Future<void> reactFeedPost(String k, String p, String e) async {
    await _rpc('social.posts', k, 'React', [p.trim(), e.trim()]);
  }

  @override
  Future<String> commentFeedPost(String k, String p, String t) async =>
      unwrapJsonString(
        await _rpc('social.posts', k, 'Comment', [p.trim(), t.trim()]),
      ) ??
      '';

  @override
  Stream<Map<String, dynamic>> watchSpaceChanged(String id) =>
      session.watchSignal('spaces', id.trim(), 'spaces.changed');
}

final class NoopSpacesClient implements SpacesClient {
  const NoopSpacesClient();
  @override
  Future<String> commentFeedPost(String k, String p, String t) async => '';
  @override
  Future<SpaceChannelDto> createChannel(
    String s,
    String n,
    SpaceChannelKind k, {
    String? categoryId,
    String? topic,
  }) async => SpaceChannelDto(
    channelId: n,
    categoryId: categoryId ?? 'cat-general',
    name: n,
    kind: k,
    backingNeuronKey: 'conversations/space-$s-$n',
  );
  @override
  Future<String> createInviteUri(
    String s, {
    SpaceRole role = SpaceRole.member,
  }) async => '';
  @override
  Future<SpaceSnapshotDto> createSpace(
    String t, {
    String? icon,
    String? accentHex,
  }) async => SpaceSnapshotDto(spaceId: 'main', title: t);
  @override
  Future<CrystallizedThreadSkillDto> crystallizeThreadSkill(
    String s,
    String c,
    String t, {
    String? summary,
  }) async => CrystallizedThreadSkillDto(
    skillId: 'skill-1',
    title: t,
    summary: summary ?? '',
    sourceThreadId: c,
    casSha256: '',
  );
  @override
  Future<List<SpaceFeedPostDto>> getFeedPosts(String k) async => const [];
  @override
  Future<SpaceSnapshotDto> getSpaceSnapshot(String id) async =>
      SpaceSnapshotDto(spaceId: id, title: id);
  @override
  Future<SpaceSnapshotDto> joinByInvite(String u) async =>
      const SpaceSnapshotDto(spaceId: 'main', title: 'Space');
  @override
  Future<List<SpaceSummaryDto>> listSpaces() async => const [];
  @override
  Future<String> publishFeedPost(String k, String t, {String? title}) async =>
      '';
  @override
  Future<void> reactFeedPost(String k, String p, String e) async {}
  @override
  Stream<Map<String, dynamic>> watchSpaceChanged(String id) =>
      const Stream.empty();
}
