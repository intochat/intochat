import 'dart:async';

import 'package:flutter/foundation.dart';

import 'spaces_client.dart';

enum ChatRightDrawerTab { subThread, pinned, members }

final class ActiveVoiceLoungeState {
  const ActiveVoiceLoungeState({
    required this.spaceId,
    required this.channelId,
    required this.channelName,
    this.muted = false,
    this.deafened = false,
    this.screenSharing60Fps = false,
  });

  final String spaceId, channelId, channelName;
  final bool muted, deafened, screenSharing60Fps;

  ActiveVoiceLoungeState copyWith({
    bool? muted,
    bool? deafened,
    bool? screenSharing60Fps,
  }) => ActiveVoiceLoungeState(
    spaceId: spaceId,
    channelId: channelId,
    channelName: channelName,
    muted: muted ?? this.muted,
    deafened: deafened ?? this.deafened,
    screenSharing60Fps: screenSharing60Fps ?? this.screenSharing60Fps,
  );
}

class SpacesController extends ChangeNotifier {
  SpacesController({required this.client, this.onSelectConversationThread});

  final SpacesClient client;
  final Future<void> Function(String threadId)? onSelectConversationThread;

  List<SpaceSummaryDto> _spaces = const [];
  String? _activeSpaceId, _activeChannelId, _subThreadRootEntryId;
  SpaceSnapshotDto? _activeSpace;
  final Set<String> _collapsedCategories = <String>{};
  final Set<String> _installedSkillIds = <String>{};
  List<SpaceFeedPostDto> _feedPosts = const [];
  bool _loadingFeed = false, _rightDrawerOpen = false, _disposed = false;
  ChatRightDrawerTab _rightDrawerTab = ChatRightDrawerTab.members;
  ActiveVoiceLoungeState? _voiceLounge;
  StreamSubscription<Map<String, dynamic>>? _spaceWatchSub;

  List<SpaceSummaryDto> get spaces => _spaces;
  String? get activeSpaceId => _activeSpaceId;
  bool get isMyBrainMode => _activeSpaceId == null;
  SpaceSnapshotDto? get activeSpace => _activeSpace;
  String? get activeChannelId => _activeChannelId;
  List<SpaceFeedPostDto> get feedPosts => _feedPosts;
  bool get loadingFeed => _loadingFeed;
  bool get rightDrawerOpen => _rightDrawerOpen;
  ChatRightDrawerTab get rightDrawerTab => _rightDrawerTab;
  String? get subThreadRootEntryId => _subThreadRootEntryId;
  ActiveVoiceLoungeState? get voiceLounge => _voiceLounge;
  bool isCategoryCollapsed(String id) => _collapsedCategories.contains(id);
  bool isSkillInstalled(String id) => _installedSkillIds.contains(id);

  SpaceChannelDto? get activeChannel {
    final snap = _activeSpace;
    if (snap == null || snap.channels.isEmpty) return null;
    for (final ch in snap.channels) {
      if (ch.channelId == _activeChannelId) return ch;
    }
    return snap.channels.first;
  }

  Future<void> initialize() async {
    try {
      _spaces = await client.listSpaces();
      _notify();
    } catch (_) {}
  }

  void selectMyBrain() {
    if (_activeSpaceId == null) return;
    _activeSpaceId = _activeChannelId = null;
    _activeSpace = null;
    unawaited(_spaceWatchSub?.cancel());
    _spaceWatchSub = null;
    _notify();
  }

  Future<void> selectSpace(String spaceId) async {
    final clean = spaceId.trim();
    if (clean.isEmpty) return;
    _activeSpaceId = clean;
    _notify();
    await _spaceWatchSub?.cancel();
    _spaceWatchSub = client
        .watchSpaceChanged(clean)
        .listen((_) => unawaited(_reloadActiveSpace()), onError: (Object _) {});
    await _reloadActiveSpace();
  }

  Future<void> _reloadActiveSpace() async {
    final id = _activeSpaceId;
    if (id == null) return;
    try {
      final snap = await client.getSpaceSnapshot(id);
      if (_disposed || _activeSpaceId != id) return;
      _activeSpace = snap;
      final preferred = _activeChannelId ?? snap.defaultChannelId;
      final matched = snap.channels.any((c) => c.channelId == preferred)
          ? preferred
          : (snap.channels.isNotEmpty ? snap.channels.first.channelId : null);
      if (matched != null) {
        await selectChannel(matched);
      } else {
        _notify();
      }
    } catch (_) {
      _notify();
    }
  }

  Future<void> selectChannel(String channelId) async {
    final snap = _activeSpace;
    if (snap == null) return;
    final target = snap.channels
        .where((c) => c.channelId == channelId)
        .firstOrNull;
    if (target == null) return;
    if (target.kind == SpaceChannelKind.voiceStage) {
      connectVoiceLounge(snap.spaceId, target.channelId, target.name);
      return;
    }
    _activeChannelId = target.channelId;
    _subThreadRootEntryId = null;
    _notify();
    if (target.kind == SpaceChannelKind.feed) {
      await refreshFeed();
    } else {
      await onSelectConversationThread?.call(target.conversationThreadId);
    }
  }

  void toggleCategory(String id) {
    if (!_collapsedCategories.remove(id)) _collapsedCategories.add(id);
    _notify();
  }

  Future<void> createSpace(String title) async {
    final snap = await client.createSpace(title);
    _spaces = await client.listSpaces();
    await selectSpace(snap.spaceId);
  }

  Future<void> joinSpace(String inviteUri) async {
    final snap = await client.joinByInvite(inviteUri);
    _spaces = await client.listSpaces();
    await selectSpace(snap.spaceId);
  }

  Future<void> createChannel(
    String name,
    SpaceChannelKind kind, {
    String? categoryId,
    String? topic,
  }) async {
    final id = _activeSpaceId;
    if (id == null) return;
    final created = await client.createChannel(
      id,
      name,
      kind,
      categoryId: categoryId,
      topic: topic,
    );
    await _reloadActiveSpace();
    await selectChannel(created.channelId);
  }

  Future<void> refreshFeed() async {
    final ch = activeChannel;
    if (ch == null || ch.kind != SpaceChannelKind.feed) return;
    _loadingFeed = true;
    _notify();
    try {
      _feedPosts = await client.getFeedPosts(ch.postsNeuronKey);
    } finally {
      _loadingFeed = false;
      _notify();
    }
  }

  Future<void> publishFeedPost(String text, {String? title}) async {
    final ch = activeChannel;
    if (ch == null || ch.kind != SpaceChannelKind.feed) return;
    await client.publishFeedPost(ch.postsNeuronKey, text, title: title);
    await refreshFeed();
  }

  Future<void> reactFeedPost(String postId, String emoji) async {
    final ch = activeChannel;
    if (ch == null || ch.kind != SpaceChannelKind.feed) return;
    await client.reactFeedPost(ch.postsNeuronKey, postId, emoji);
    await refreshFeed();
  }

  Future<void> commentFeedPost(String postId, String text) async {
    final ch = activeChannel;
    if (ch == null || ch.kind != SpaceChannelKind.feed) return;
    await client.commentFeedPost(ch.postsNeuronKey, postId, text);
    await refreshFeed();
  }

  Future<CrystallizedThreadSkillDto?> crystallizeActiveChannel(
    String title, {
    String? summary,
  }) async {
    final spaceId = _activeSpaceId, ch = activeChannel;
    if (spaceId == null || ch == null) return null;
    final skill = await client.crystallizeThreadSkill(
      spaceId,
      ch.channelId,
      title,
      summary: summary,
    );
    _notify();
    return skill;
  }

  void markSkillInstalled(String id) {
    _installedSkillIds.add(id);
    _notify();
  }

  void openSubThread(String rootEntryId) {
    _subThreadRootEntryId = rootEntryId;
    _rightDrawerTab = ChatRightDrawerTab.subThread;
    _rightDrawerOpen = true;
    _notify();
  }

  void toggleRightDrawer({ChatRightDrawerTab? tab}) {
    if (tab != null && (!_rightDrawerOpen || _rightDrawerTab != tab)) {
      _rightDrawerTab = tab;
      _rightDrawerOpen = true;
    } else {
      _rightDrawerOpen = !_rightDrawerOpen;
    }
    _notify();
  }

  void closeRightDrawer() {
    if (!_rightDrawerOpen) return;
    _rightDrawerOpen = false;
    _notify();
  }

  void connectVoiceLounge(String s, String c, String n) {
    _voiceLounge = ActiveVoiceLoungeState(
      spaceId: s,
      channelId: c,
      channelName: n,
    );
    _notify();
  }

  void toggleVoiceMute() {
    if (_voiceLounge case final v?) {
      _voiceLounge = v.copyWith(muted: !v.muted);
      _notify();
    }
  }

  void toggleVoiceDeafen() {
    if (_voiceLounge case final v?) {
      final d = !v.deafened;
      _voiceLounge = v.copyWith(deafened: d, muted: d ? true : v.muted);
      _notify();
    }
  }

  void toggleVoiceScreenShare60Fps() {
    if (_voiceLounge case final v?) {
      _voiceLounge = v.copyWith(screenSharing60Fps: !v.screenSharing60Fps);
      _notify();
    }
  }

  void disconnectVoiceLounge() {
    if (_voiceLounge == null) return;
    _voiceLounge = null;
    _notify();
  }

  void _notify() {
    if (!_disposed) notifyListeners();
  }

  @override
  void dispose() {
    _disposed = true;
    unawaited(_spaceWatchSub?.cancel());
    super.dispose();
  }
}
