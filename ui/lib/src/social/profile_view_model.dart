import 'package:flutter/foundation.dart';

import 'social_models.dart';

/// Top-level sections inside the unified IntoChat window sidebar.
enum IntoChatSection { profile, friends, chat, workspace }

/// Repository contract isolating data fetching/mutations from the ViewModel.
abstract interface class SocialRepository {
  Future<SocialProfile> loadProfile();
  Future<List<LivingPost>> loadFeed();
  Future<List<UnifiedContact>> loadContacts();
  Future<LivingPost> publishNote(String markdown);
  Future<LivingPost> publishLivingApp({
    required String caption,
    required String appId,
    required String title,
    String? forkedFrom,
  });
  Future<void> sendFriendRequest(String handle, {String note = ''});
  Future<String> mintFriendCode();
}

/// Official Flutter MVVM ViewModel for the unified IntoChat Social & Workspace window.
///
/// Holds ephemeral UI state (active section, selected contact, composer draft) locally
/// so every interaction is 0ms with zero server round-trips on keystroke.
class ProfileViewModel extends ChangeNotifier {
  ProfileViewModel(this._repository);

  final SocialRepository _repository;

  IntoChatSection _section = IntoChatSection.profile;
  IntoChatSection get section => _section;

  String? _activeChatHandle;
  String? get activeChatHandle => _activeChatHandle;

  String? _activeWorkspaceId;
  String? get activeWorkspaceId => _activeWorkspaceId;

  SocialProfile _profile = const SocialProfile(
    handle: 'user',
    displayName: 'User',
    bio: 'Personal AI brain, friends, and living mini-apps.',
  );
  SocialProfile get profile => _profile;

  List<LivingPost> _posts = const [];
  List<LivingPost> get posts => _posts;

  List<UnifiedContact> _contacts = const [];
  List<UnifiedContact> get contacts => _contacts;

  bool _loading = false;
  bool get loading => _loading;

  bool _publishing = false;
  bool get publishing => _publishing;

  String? _mintedCode;
  String? get mintedCode => _mintedCode;

  String? _notice;
  String? get notice => _notice;

  List<UnifiedContact> get humanFriends =>
      _contacts.where((c) => c.kind == ContactKind.humanFriend).toList();

  List<UnifiedContact> get agents =>
      _contacts.where((c) => c.kind != ContactKind.humanFriend).toList();

  Future<void> loadAll() async {
    _loading = true;
    notifyListeners();
    try {
      final results = await Future.wait<Object>([
        _repository.loadProfile(),
        _repository.loadFeed(),
        _repository.loadContacts(),
      ]);
      _profile = results[0] as SocialProfile;
      _posts = results[1] as List<LivingPost>;
      _contacts = results[2] as List<UnifiedContact>;
    } finally {
      _loading = false;
      notifyListeners();
    }
  }

  void selectSection(IntoChatSection next) {
    if (_section == next) return;
    _section = next;
    _notice = null;
    notifyListeners();
  }

  void openChat(String handle) {
    _section = IntoChatSection.chat;
    _activeChatHandle = handle;
    _notice = null;
    notifyListeners();
  }

  void openWorkspace(String workspaceId) {
    _section = IntoChatSection.workspace;
    _activeWorkspaceId = workspaceId;
    _notice = null;
    notifyListeners();
  }

  Future<void> publishNote(String text) async {
    final trimmed = text.trim();
    if (trimmed.isEmpty || _publishing) return;
    _publishing = true;
    notifyListeners();
    try {
      final created = await _repository.publishNote(trimmed);
      _posts = [created, ..._posts];
    } finally {
      _publishing = false;
      notifyListeners();
    }
  }

  Future<void> publishLivingApp({
    required String caption,
    required String appId,
    required String title,
    String? forkedFrom,
  }) async {
    final cleanAppId = appId.trim();
    if (cleanAppId.isEmpty || _publishing) return;
    _publishing = true;
    notifyListeners();
    try {
      final created = await _repository.publishLivingApp(
        caption: caption.trim().isEmpty ? title.trim() : caption.trim(),
        appId: cleanAppId,
        title: title.trim().isEmpty ? cleanAppId : title.trim(),
        forkedFrom: forkedFrom,
      );
      _posts = [created, ..._posts];
    } finally {
      _publishing = false;
      notifyListeners();
    }
  }

  Future<void> forkLivingApp(LivingAppPayload app) => publishLivingApp(
        caption: 'Forked ${app.title}',
        appId: app.appId,
        title: '${app.title} (Remix)',
        forkedFrom: app.appId,
      );

  void toggleLike(String postId) {
    _posts = [
      for (final p in _posts)
        if (p.id == postId)
          p.copyWith(
            likedByMe: !p.likedByMe,
            reactionCount: p.likedByMe ? p.reactionCount - 1 : p.reactionCount + 1,
          )
        else
          p,
    ];
    notifyListeners();
  }

  Future<void> sendFriendRequest(String handle, {String note = ''}) async {
    final clean = handle.trim();
    if (clean.isEmpty) return;
    await _repository.sendFriendRequest(clean, note: note.trim());
    _notice = 'Friend request sent to $clean';
    notifyListeners();
  }

  Future<void> mintFriendCode() async {
    _mintedCode = await _repository.mintFriendCode();
    notifyListeners();
  }
}
