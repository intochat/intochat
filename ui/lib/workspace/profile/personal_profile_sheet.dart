import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import '../../src/chat/picked_file_bytes.dart';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../friends/friends_client.dart';
import 'personal_profile_client.dart';

enum PersonalProfileTab { overview, friends, posts }

/// Shows the Personal Profile & Account Identity modal dialog (`DESIGN.md §15`),
/// enabling the user to verify their identity (picture, display name, `@handle`,
/// email, account/brain ID, residency), upload a profile picture or edit their
/// details, inspect connected friends, and publish/view/react/comment on posts.
Future<void> showPersonalProfileDialog(
  BuildContext context, {
  BrainSessionController? session,
  IntoChatOSUiClient? uiClient,
  PersonalProfileClient? profileClient,
  FriendsClient? friendsClient,
  PersonalProfileTab initialTab = PersonalProfileTab.overview,
  VoidCallback? onOpenFullSettings,
  VoidCallback? onOpenFriendsWorkspace,
  VoidCallback? onSaveGuestBrain,
  ValueChanged<PersonalProfileDto>? onProfileUpdated,
}) {
  return showDialog<void>(
    context: context,
    builder: (_) => Dialog(
      backgroundColor: Colors.transparent,
      insetPadding: const EdgeInsets.symmetric(horizontal: 20, vertical: 24),
      child: PersonalProfileSheet(
        session: session,
        uiClient: uiClient ?? session?.client,
        profileClient:
            profileClient ??
            (session != null
                ? BrainPersonalProfileClient(session: session)
                : null),
        friendsClient:
            friendsClient ??
            (session != null ? BrainFriendsClient(session: session) : null),
        initialTab: initialTab,
        onOpenFullSettings: onOpenFullSettings,
        onOpenFriendsWorkspace: onOpenFriendsWorkspace,
        onSaveGuestBrain: onSaveGuestBrain,
        onProfileUpdated: onProfileUpdated,
      ),
    ),
  );
}

class PersonalProfileSheet extends StatefulWidget {
  const PersonalProfileSheet({
    super.key,
    this.session,
    this.uiClient,
    this.profileClient,
    this.friendsClient,
    this.initialTab = PersonalProfileTab.overview,
    this.onOpenFullSettings,
    this.onOpenFriendsWorkspace,
    this.onSaveGuestBrain,
    this.onProfileUpdated,
  });

  final BrainSessionController? session;
  final IntoChatOSUiClient? uiClient;
  final PersonalProfileClient? profileClient;
  final FriendsClient? friendsClient;
  final PersonalProfileTab initialTab;
  final VoidCallback? onOpenFullSettings;
  final VoidCallback? onOpenFriendsWorkspace;
  final VoidCallback? onSaveGuestBrain;
  final ValueChanged<PersonalProfileDto>? onProfileUpdated;

  @override
  State<PersonalProfileSheet> createState() => _PersonalProfileSheetState();
}

class _PersonalProfileSheetState extends State<PersonalProfileSheet> {
  static const int _maxInlineAvatarBytes = 256 * 1024;

  late PersonalProfileTab _tab = widget.initialTab;
  final _displayNameCtrl = TextEditingController();
  final _handleCtrl = TextEditingController();
  final _bioCtrl = TextEditingController();
  final _avatarUrlCtrl = TextEditingController();
  final _postTitleCtrl = TextEditingController();
  final _postTextCtrl = TextEditingController();
  final Map<String, TextEditingController> _commentCtrls = {};

  PersonalProfileDto _profile = const PersonalProfileDto();
  FriendsDirectoryDto _friendsDir = const FriendsDirectoryDto();
  List<SocialPostDto> _ownPosts = const [];
  List<SocialPostDto> _friendPosts = const [];

  SocialPostVisibility _draftVisibility = SocialPostVisibility.friends;
  bool _loading = true;
  bool _savingProfile = false;
  bool _publishingPost = false;
  String? _statusBanner;
  bool _statusIsError = false;

  @override
  void initState() {
    super.initState();
    _seedFallbackFromClient();
    unawaited(_loadAll());
  }

  @override
  void dispose() {
    _displayNameCtrl.dispose();
    _handleCtrl.dispose();
    _bioCtrl.dispose();
    _avatarUrlCtrl.dispose();
    _postTitleCtrl.dispose();
    _postTextCtrl.dispose();
    for (final c in _commentCtrls.values) {
      c.dispose();
    }
    super.dispose();
  }

  void _seedFallbackFromClient() {
    final client = widget.uiClient;
    if (client == null) return;
    _displayNameCtrl.text = client.displayName ?? '';
    _avatarUrlCtrl.text = client.avatarUrl ?? '';
    final acc = client.accountId ?? client.principalId ?? 'user';
    _handleCtrl.text = acc.replaceFirst(RegExp(r'^@+'), '');
  }

  Future<void> _loadAll() async {
    setState(() => _loading = true);
    final pClient = widget.profileClient;
    final fClient = widget.friendsClient;

    PersonalProfileDto loadedProfile = _profile;
    FriendsDirectoryDto loadedFriends = _friendsDir;
    List<SocialPostDto> loadedOwnPosts = _ownPosts;
    final loadedFriendPosts = <SocialPostDto>[];

    if (pClient != null) {
      try {
        loadedProfile = await pClient.readProfile();
      } catch (_) {}
      try {
        loadedOwnPosts = await pClient.listOwnPosts();
      } catch (_) {}
    }

    if (fClient != null) {
      try {
        loadedFriends = await fClient.getDirectory();
      } catch (_) {}
    }

    if (pClient != null && loadedFriends.friends.isNotEmpty) {
      for (final friend in loadedFriends.friends.take(8)) {
        if (friend.brainId.isEmpty) continue;
        try {
          final posts = await pClient.listFriendPosts(
            friendBrainId: friend.brainId,
            friendDisplayName: friend.displayName,
          );
          loadedFriendPosts.addAll(posts);
        } catch (_) {}
      }
      loadedFriendPosts.sort((a, b) {
        final aTime = a.createdAt ?? DateTime.fromMillisecondsSinceEpoch(0);
        final bTime = b.createdAt ?? DateTime.fromMillisecondsSinceEpoch(0);
        return bTime.compareTo(aTime);
      });
    }

    if (!mounted) return;
    final client = widget.uiClient;
    final resolvedName =
        (loadedProfile.displayName.isNotEmpty &&
            loadedProfile.displayName != 'User')
        ? loadedProfile.displayName
        : (client?.displayName?.isNotEmpty == true
              ? client!.displayName!
              : (loadedProfile.displayName.isNotEmpty
                    ? loadedProfile.displayName
                    : 'Owner'));
    final resolvedAvatar = loadedProfile.avatarUrl.isNotEmpty
        ? loadedProfile.avatarUrl
        : (client?.avatarUrl ?? '');
    final resolvedHandle = loadedProfile.handle.isNotEmpty
        ? loadedProfile.handle
        : (loadedFriends.ownHandle.isNotEmpty
              ? loadedFriends.ownHandle
              : (client?.accountId ?? 'user'));

    setState(() {
      _profile = PersonalProfileDto(
        handle: resolvedHandle,
        displayName: resolvedName,
        bio: loadedProfile.bio,
        avatarUrl: resolvedAvatar,
        pinnedApps: loadedProfile.pinnedApps,
      );
      _friendsDir = loadedFriends;
      _ownPosts = loadedOwnPosts;
      _friendPosts = loadedFriendPosts;
      _displayNameCtrl.text = resolvedName;
      _handleCtrl.text = resolvedHandle;
      _bioCtrl.text = loadedProfile.bio;
      _avatarUrlCtrl.text = resolvedAvatar;
      _loading = false;
    });
  }

  Future<void> _pickAvatarPhoto() async {
    try {
      final picked = await OsFilePicker.pickFiles(
        context,
        type: FileType.image,
        withData: true,
      );
      final file = picked?.files.firstOrNull;
      final Uint8List? bytes = file?.bytes;
      if (file == null || bytes == null || bytes.isEmpty || !mounted) return;
      if (bytes.length > _maxInlineAvatarBytes) {
        setState(() {
          _statusBanner =
              'Please choose an avatar image under 256 KB (selected ${(bytes.length / 1024).round()} KB), or paste an HTTPS image URL.';
          _statusIsError = true;
        });
        return;
      }
      final ext = file.name.split('.').last.toLowerCase();
      final mime = switch (ext) {
        'jpg' || 'jpeg' => 'image/jpeg',
        'webp' => 'image/webp',
        'gif' => 'image/gif',
        _ => 'image/png',
      };
      final dataUri = 'data:$mime;base64,${base64Encode(bytes)}';
      setState(() {
        _avatarUrlCtrl.text = dataUri;
        _statusBanner = 'Photo staged. Click "Save profile" to apply.';
        _statusIsError = false;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _statusBanner = 'Could not load image file: $e';
        _statusIsError = true;
      });
    }
  }

  Future<void> _saveProfile() async {
    final pClient = widget.profileClient;
    if (pClient == null || _savingProfile) return;
    final cleanName = _displayNameCtrl.text.trim();
    final cleanHandle = _handleCtrl.text.trim().replaceFirst(
      RegExp(r'^@+'),
      '',
    );
    if (cleanName.isEmpty) {
      setState(() {
        _statusBanner = 'Display name cannot be empty.';
        _statusIsError = true;
      });
      return;
    }
    if (cleanHandle.isEmpty) {
      setState(() {
        _statusBanner = 'Handle cannot be empty.';
        _statusIsError = true;
      });
      return;
    }

    setState(() {
      _savingProfile = true;
      _statusBanner = null;
    });
    try {
      final updated = await pClient.updateProfile(
        handle: cleanHandle,
        displayName: cleanName,
        bio: _bioCtrl.text.trim(),
        avatarUrl: _avatarUrlCtrl.text.trim(),
        pinnedApps: _profile.pinnedApps,
      );
      widget.uiClient?.displayName = updated.displayName;
      if (updated.avatarUrl.isNotEmpty) {
        widget.uiClient?.avatarUrl = updated.avatarUrl;
      }
      widget.onProfileUpdated?.call(updated);
      if (!mounted) return;
      setState(() {
        _profile = updated;
        _savingProfile = false;
        _statusBanner =
            'Saved profile: ${updated.displayName} (@${updated.handle}).';
        _statusIsError = false;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _savingProfile = false;
        _statusBanner = 'Could not save profile: $e';
        _statusIsError = true;
      });
    }
  }

  Future<void> _publishPost() async {
    final pClient = widget.profileClient;
    final text = _postTextCtrl.text.trim();
    if (pClient == null || _publishingPost || text.isEmpty) return;
    setState(() {
      _publishingPost = true;
      _statusBanner = null;
    });
    try {
      await pClient.publishPost(
        text: text,
        title: _postTitleCtrl.text.trim(),
        visibility: _draftVisibility,
      );
      final refreshed = await pClient.listOwnPosts();
      if (!mounted) return;
      setState(() {
        _ownPosts = refreshed;
        _postTitleCtrl.clear();
        _postTextCtrl.clear();
        _publishingPost = false;
        _statusBanner = 'Post published to ${_draftVisibility.label}.';
        _statusIsError = false;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _publishingPost = false;
        _statusBanner = 'Could not publish post: $e';
        _statusIsError = true;
      });
    }
  }

  Future<void> _toggleReaction(SocialPostDto post, String emoji) async {
    final pClient = widget.profileClient;
    if (pClient == null) return;
    try {
      await pClient.reactToPost(
        postId: post.id,
        reaction: emoji,
        targetBrainId: post.authorBrainId,
      );
      await _loadAll();
    } catch (_) {}
  }

  Future<void> _submitComment(SocialPostDto post) async {
    final pClient = widget.profileClient;
    final ctrl = _commentCtrls[post.id];
    final text = ctrl?.text.trim() ?? '';
    if (pClient == null || text.isEmpty) return;
    try {
      await pClient.commentOnPost(
        postId: post.id,
        text: text,
        targetBrainId: post.authorBrainId,
      );
      ctrl?.clear();
      await _loadAll();
    } catch (_) {}
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final t = UiTokens.of(context);
    final client = widget.uiClient;
    final isGuest = client?.isGuestSession ?? false;
    final email = client?.email;
    final accountId = client?.accountId ?? client?.principalId ?? 'owner';
    final brainId =
        widget.session?.brainId ?? client?.defaultBrainId ?? accountId;
    final idp = client?.identityProvider;
    final authMethod = client?.authMethod;

    final liveAvatar = _avatarUrlCtrl.text.trim().isNotEmpty
        ? _avatarUrlCtrl.text.trim()
        : _profile.avatarUrl;
    final liveName = _displayNameCtrl.text.trim().isNotEmpty
        ? _displayNameCtrl.text.trim()
        : (_profile.displayName.isNotEmpty ? _profile.displayName : accountId);
    final liveHandle = _handleCtrl.text.trim().isNotEmpty
        ? _handleCtrl.text.trim().replaceFirst(RegExp(r'^@+'), '')
        : _profile.handle;

    return ConstrainedBox(
      constraints: const BoxConstraints(maxWidth: 660, maxHeight: 720),
      child: Material(
        color: c.surfaceCard,
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(t.panel),
          side: BorderSide(color: c.borderHairline),
        ),
        clipBehavior: Clip.antiAlias,
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            // Header banner
            Container(
              padding: const EdgeInsets.fromLTRB(20, 18, 16, 16),
              decoration: BoxDecoration(
                color: c.surfaceSunk,
                border: Border(bottom: BorderSide(color: c.borderHairline)),
              ),
              child: Row(
                crossAxisAlignment: CrossAxisAlignment.center,
                children: [
                  Stack(
                    clipBehavior: Clip.none,
                    children: [
                      UiAvatar(
                        key: const ValueKey('personal-profile-hero-avatar'),
                        name: liveName,
                        imageUrl: liveAvatar.isEmpty ? null : liveAvatar,
                        size: 56,
                      ),
                      Positioned(
                        right: -2,
                        bottom: -2,
                        child: Tooltip(
                          message: 'Upload profile photo',
                          child: InkWell(
                            key: const ValueKey(
                              'personal-profile-upload-photo',
                            ),
                            onTap: _pickAvatarPhoto,
                            borderRadius: BorderRadius.circular(99),
                            child: Container(
                              width: 24,
                              height: 24,
                              decoration: BoxDecoration(
                                color: c.accent,
                                shape: BoxShape.circle,
                                border: Border.all(
                                  color: c.surfaceCard,
                                  width: 2,
                                ),
                              ),
                              child: Icon(
                                LucideIcons.camera,
                                size: 12,
                                color: c.onAccent,
                              ),
                            ),
                          ),
                        ),
                      ),
                    ],
                  ),
                  const SizedBox(width: 14),
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Row(
                          children: [
                            Flexible(
                              child: Text(
                                liveName,
                                key: const ValueKey(
                                  'personal-profile-hero-name',
                                ),
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                                style: UiType.displayStyle(
                                  20,
                                  weight: FontWeight.w700,
                                  color: c.textStrong,
                                ),
                              ),
                            ),
                            const SizedBox(width: 8),
                            Container(
                              padding: const EdgeInsets.symmetric(
                                horizontal: 8,
                                vertical: 3,
                              ),
                              decoration: BoxDecoration(
                                color: c.surfaceCard,
                                borderRadius: BorderRadius.circular(99),
                                border: Border.all(color: c.borderHairline),
                              ),
                              child: Row(
                                mainAxisSize: MainAxisSize.min,
                                children: [
                                  Icon(
                                    isGuest
                                        ? LucideIcons.clock
                                        : LucideIcons.shieldCheck,
                                    size: 12,
                                    color: isGuest ? c.working : c.done,
                                  ),
                                  const SizedBox(width: 5),
                                  Text(
                                    isGuest
                                        ? 'Guest · Temp RAM'
                                        : 'Verified Brain',
                                    style: UiType.textStyle(
                                      11.5,
                                      weight: FontWeight.w600,
                                      color: c.textBody,
                                    ),
                                  ),
                                ],
                              ),
                            ),
                          ],
                        ),
                        const SizedBox(height: 3),
                        Text(
                          [
                            '@$liveHandle',
                            if (email != null && email.isNotEmpty) email,
                            'Brain: $brainId',
                          ].join('  ·  '),
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: UiType.textStyle(12.5, color: c.textMuted),
                        ),
                      ],
                    ),
                  ),
                  IconButton(
                    key: const ValueKey('personal-profile-close-btn'),
                    tooltip: 'Close',
                    onPressed: () => Navigator.of(context).pop(),
                    icon: Icon(LucideIcons.x, size: 18, color: c.textMuted),
                  ),
                ],
              ),
            ),

            // Tab bar
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 8),
              decoration: BoxDecoration(
                color: c.surfaceCard,
                border: Border(bottom: BorderSide(color: c.borderHairline)),
              ),
              child: Row(
                children: [
                  Expanded(
                    child: SingleChildScrollView(
                      scrollDirection: Axis.horizontal,
                      child: Row(
                        children: [
                          _TabPill(
                            tabKey: const ValueKey(
                              'personal-profile-tab-overview',
                            ),
                            icon: LucideIcons.userCheck,
                            label: 'Profile & Identity',
                            selected: _tab == PersonalProfileTab.overview,
                            onTap: () => setState(
                              () => _tab = PersonalProfileTab.overview,
                            ),
                          ),
                          const SizedBox(width: 6),
                          _TabPill(
                            tabKey: const ValueKey(
                              'personal-profile-tab-friends',
                            ),
                            icon: LucideIcons.users,
                            label: 'Friends (${_friendsDir.friends.length})',
                            selected: _tab == PersonalProfileTab.friends,
                            onTap: () => setState(
                              () => _tab = PersonalProfileTab.friends,
                            ),
                          ),
                          const SizedBox(width: 6),
                          _TabPill(
                            tabKey: const ValueKey(
                              'personal-profile-tab-posts',
                            ),
                            icon: LucideIcons.newspaper,
                            label:
                                'Posts (${_ownPosts.length + _friendPosts.length})',
                            selected: _tab == PersonalProfileTab.posts,
                            onTap: () =>
                                setState(() => _tab = PersonalProfileTab.posts),
                          ),
                        ],
                      ),
                    ),
                  ),
                  if (widget.onOpenFullSettings != null) ...[
                    const SizedBox(width: 8),
                    UiMixButton.preset(
                      key: const ValueKey('personal-profile-open-settings-btn'),
                      label: 'Settings',
                      iconData: LucideIcons.settings,
                      style: UiMixButtonStyle.link,
                      compact: true,
                      allowEllipsis: false,
                      onPressed: () {
                        Navigator.of(context).pop();
                        widget.onOpenFullSettings!();
                      },
                    ),
                  ],
                ],
              ),
            ),

            if (_statusBanner != null)
              Container(
                padding: const EdgeInsets.symmetric(
                  horizontal: 16,
                  vertical: 8,
                ),
                color: _statusIsError ? c.errorBg : c.accentTint,
                child: Row(
                  children: [
                    Icon(
                      _statusIsError
                          ? LucideIcons.circleAlert
                          : LucideIcons.check,
                      size: 14,
                      color: _statusIsError ? c.error : c.accent,
                    ),
                    const SizedBox(width: 8),
                    Expanded(
                      child: Text(
                        _statusBanner!,
                        style: UiType.textStyle(
                          12.5,
                          color: _statusIsError ? c.error : c.textStrong,
                        ),
                      ),
                    ),
                    InkWell(
                      onTap: () => setState(() => _statusBanner = null),
                      child: Icon(LucideIcons.x, size: 13, color: c.textMuted),
                    ),
                  ],
                ),
              ),

            Expanded(
              child: _loading
                  ? const Center(
                      child: UiLottie(
                        asset: 'assets/lottie/loading_orbit.json',
                        width: 48,
                        height: 48,
                        fallbackIcon: 'user',
                        semanticsLabel: 'Loading profile',
                      ),
                    )
                  : switch (_tab) {
                      PersonalProfileTab.overview => _buildOverviewTab(
                        context,
                        c,
                        t,
                        accountId: accountId,
                        brainId: brainId,
                        email: email,
                        idp: idp,
                        authMethod: authMethod,
                        isGuest: isGuest,
                      ),
                      PersonalProfileTab.friends => _buildFriendsTab(
                        context,
                        c,
                        t,
                      ),
                      PersonalProfileTab.posts => _buildPostsTab(context, c, t),
                    },
            ),
          ],
        ),
      ),
    );
  }

  Widget _buildOverviewTab(
    BuildContext context,
    UiColors c,
    UiTokens t, {
    required String accountId,
    required String brainId,
    required String? email,
    required String? idp,
    required String? authMethod,
    required bool isGuest,
  }) {
    final authSummary = isGuest
        ? 'Ephemeral Guest Session (24h Temp RAM)'
        : [
            if (idp != null && idp.isNotEmpty) idp,
            if (authMethod != null && authMethod.isNotEmpty) authMethod,
            if ((idp == null || idp.isEmpty) &&
                (authMethod == null || authMethod.isEmpty))
              'Local / Session Authenticated',
          ].join(' · ');

    return SingleChildScrollView(
      padding: const EdgeInsets.all(20),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          if (isGuest && widget.onSaveGuestBrain != null) ...[
            Container(
              padding: const EdgeInsets.all(14),
              decoration: BoxDecoration(
                color: c.accentTint,
                borderRadius: BorderRadius.circular(t.card),
                border: Border.all(color: c.accent.withValues(alpha: 0.45)),
              ),
              child: Wrap(
                alignment: WrapAlignment.spaceBetween,
                crossAxisAlignment: WrapCrossAlignment.center,
                spacing: 12,
                runSpacing: 10,
                children: [
                  ConstrainedBox(
                    constraints: const BoxConstraints(maxWidth: 380),
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Icon(LucideIcons.sparkles, size: 16, color: c.accent),
                        const SizedBox(width: 10),
                        Expanded(
                          child: Text(
                            'You are using a temporary guest brain. Sign in to claim this brain permanently and keep your keys, chats, and profile.',
                            style: UiType.textStyle(12.5, color: c.textStrong),
                          ),
                        ),
                      ],
                    ),
                  ),
                  UiMixButton.preset(
                    label: 'Save My Brain →',
                    style: UiMixButtonStyle.primary,
                    compact: true,
                    allowEllipsis: false,
                    onPressed: () {
                      Navigator.of(context).pop();
                      widget.onSaveGuestBrain!();
                    },
                  ),
                ],
              ),
            ),
            const SizedBox(height: 16),
          ],

          Text(
            'EDIT PERSONAL PROFILE',
            style: UiType.textStyle(
              11.5,
              weight: FontWeight.w700,
              color: c.textMuted,
              letterSpacing: 0.6,
            ),
          ),
          const SizedBox(height: 10),
          LayoutBuilder(
            builder: (context, constraints) {
              if (constraints.maxWidth < 460) {
                return Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    _LabeledInput(
                      fieldKey: const ValueKey('personal-profile-name-input'),
                      label: 'Display name',
                      controller: _displayNameCtrl,
                      hint: 'Your name',
                      onChanged: (_) => setState(() {}),
                    ),
                    const SizedBox(height: 12),
                    _LabeledInput(
                      fieldKey: const ValueKey('personal-profile-handle-input'),
                      label: 'Public @handle',
                      controller: _handleCtrl,
                      hint: 'handle',
                      prefixText: '@',
                      onChanged: (_) => setState(() {}),
                    ),
                  ],
                );
              }
              return Row(
                children: [
                  Expanded(
                    child: _LabeledInput(
                      fieldKey: const ValueKey('personal-profile-name-input'),
                      label: 'Display name',
                      controller: _displayNameCtrl,
                      hint: 'Your name',
                      onChanged: (_) => setState(() {}),
                    ),
                  ),
                  const SizedBox(width: 12),
                  Expanded(
                    child: _LabeledInput(
                      fieldKey: const ValueKey('personal-profile-handle-input'),
                      label: 'Public @handle',
                      controller: _handleCtrl,
                      hint: 'handle',
                      prefixText: '@',
                      onChanged: (_) => setState(() {}),
                    ),
                  ),
                ],
              );
            },
          ),
          const SizedBox(height: 12),
          Row(
            crossAxisAlignment: CrossAxisAlignment.end,
            children: [
              Expanded(
                child: _LabeledInput(
                  fieldKey: const ValueKey('personal-profile-avatar-input'),
                  label: 'Profile picture (HTTPS URL or uploaded photo)',
                  controller: _avatarUrlCtrl,
                  hint: 'https://…',
                  onChanged: (_) => setState(() {}),
                ),
              ),
              const SizedBox(width: 8),
              UiMixButton.preset(
                key: const ValueKey('personal-profile-choose-photo-btn'),
                label: 'Upload photo',
                iconData: LucideIcons.upload,
                style: UiMixButtonStyle.secondary,
                compact: true,
                allowEllipsis: false,
                onPressed: _pickAvatarPhoto,
              ),
            ],
          ),
          const SizedBox(height: 12),
          _LabeledInput(
            fieldKey: const ValueKey('personal-profile-bio-input'),
            label: 'Bio',
            controller: _bioCtrl,
            hint: 'Tell friends and collaborators who you are…',
            maxLines: 3,
          ),
          const SizedBox(height: 12),
          Align(
            alignment: Alignment.centerRight,
            child: UiMixButton.preset(
              key: const ValueKey('personal-profile-save-btn'),
              label: _savingProfile ? 'Saving…' : 'Save profile',
              iconData: LucideIcons.check,
              style: UiMixButtonStyle.primary,
              loading: _savingProfile,
              allowEllipsis: false,
              onPressed: _savingProfile || widget.profileClient == null
                  ? null
                  : _saveProfile,
            ),
          ),

          const SizedBox(height: 20),
          Divider(height: 1, color: c.borderHairline),
          const SizedBox(height: 16),
          LayoutBuilder(
            builder: (context, constraints) {
              final cols = constraints.maxWidth >= 460 ? 3 : 1;
              const gap = 10.0;
              final tileW = (constraints.maxWidth - gap * (cols - 1)) / cols;
              return Wrap(
                spacing: gap,
                runSpacing: gap,
                children: [
                  SizedBox(
                    width: tileW,
                    child: UiMetricTile(
                      tileId: 'profile-friends',
                      appId: 'friends',
                      title: 'Connected Friends',
                      value: '${_friendsDir.friends.length}',
                      statusLabel: _friendsDir.incomingRequests.isNotEmpty
                          ? '${_friendsDir.incomingRequests.length} pending'
                          : 'Active',
                      statusTone: _friendsDir.incomingRequests.isNotEmpty
                          ? TagTone.working
                          : TagTone.done,
                    ),
                  ),
                  SizedBox(
                    width: tileW,
                    child: UiMetricTile(
                      tileId: 'profile-posts',
                      appId: 'post',
                      title: 'Brain Posts',
                      value: '${_ownPosts.length}',
                      delta: '${_friendPosts.length} from friends',
                    ),
                  ),
                  SizedBox(
                    width: tileW,
                    child: UiMetricTile(
                      tileId: 'profile-custody',
                      appId: 'vault',
                      title: 'Identity Custody',
                      value: isGuest ? 'Temp' : '100%',
                      statusLabel: isGuest ? 'Guest RAM' : 'Verified',
                      statusTone: isGuest ? TagTone.working : TagTone.done,
                    ),
                  ),
                ],
              );
            },
          ),
          const SizedBox(height: 18),
          Text(
            'VERIFIED ACCOUNT & BRAIN INFORMATION',
            style: UiType.textStyle(
              11.5,
              weight: FontWeight.w600,
              color: c.textSubtle,
            ),
          ),
          const SizedBox(height: 10),
          Container(
            decoration: BoxDecoration(
              color: c.surfaceSunk,
              borderRadius: BorderRadius.circular(t.card),
              border: Border.all(color: c.borderHairline),
            ),
            child: Column(
              children: [
                _InfoFactRow(
                  label: 'Email',
                  value: (email != null && email.isNotEmpty)
                      ? email
                      : 'Local brain session (no external email)',
                ),
                Divider(height: 1, color: c.borderHairline),
                _InfoFactRow(label: 'Account ID', value: accountId),
                Divider(height: 1, color: c.borderHairline),
                _InfoFactRow(label: 'Active Brain ID', value: brainId),
                Divider(height: 1, color: c.borderHairline),
                _InfoFactRow(label: 'Authentication', value: authSummary),
                Divider(height: 1, color: c.borderHairline),
                _InfoFactRow(
                  label: 'Public Profile Page',
                  value: _profile.handle.isEmpty
                      ? 'Set a public @handle above'
                      : '/@${_profile.handle}  (also /${_profile.handle})',
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildFriendsTab(BuildContext context, UiColors c, UiTokens t) {
    final friends = _friendsDir.friends;
    final incoming = _friendsDir.incomingRequests;

    return SingleChildScrollView(
      padding: const EdgeInsets.all(20),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Expanded(
                child: Text(
                  'Connected Friends (${friends.length})',
                  style: UiType.textStyle(
                    14,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
              ),
              if (widget.onOpenFriendsWorkspace != null)
                UiMixButton.preset(
                  key: const ValueKey('personal-profile-open-friends-btn'),
                  label: 'Add or Manage Friends →',
                  iconData: LucideIcons.userPlus,
                  style: UiMixButtonStyle.primary,
                  compact: true,
                  allowEllipsis: false,
                  onPressed: () {
                    Navigator.of(context).pop();
                    widget.onOpenFriendsWorkspace!();
                  },
                ),
            ],
          ),
          if (incoming.isNotEmpty) ...[
            const SizedBox(height: 10),
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 9),
              decoration: BoxDecoration(
                color: c.accentTint,
                borderRadius: BorderRadius.circular(t.sm),
                border: Border.all(color: c.accent.withValues(alpha: 0.35)),
              ),
              child: Text(
                'You have ${incoming.length} pending incoming friend request(s). Open People & Friends to accept.',
                style: UiType.textStyle(12.5, color: c.textStrong),
              ),
            ),
          ],
          const SizedBox(height: 14),
          if (friends.isEmpty)
            Container(
              padding: const EdgeInsets.all(24),
              decoration: BoxDecoration(
                color: c.surfaceSunk,
                borderRadius: BorderRadius.circular(t.card),
                border: Border.all(color: c.borderHairline),
              ),
              child: Column(
                children: [
                  Icon(LucideIcons.users, size: 28, color: c.textMuted),
                  const SizedBox(height: 8),
                  Text(
                    'No connected friends yet',
                    style: UiType.textStyle(
                      13.5,
                      weight: FontWeight.w600,
                      color: c.textStrong,
                    ),
                  ),
                  const SizedBox(height: 4),
                  Text(
                    'Claim your @${_profile.handle} handle and share a 15-minute friend code or search by @handle in People & Friends.',
                    textAlign: TextAlign.center,
                    style: UiType.textStyle(12.5, color: c.textMuted),
                  ),
                ],
              ),
            )
          else
            for (final f in friends)
              Container(
                margin: const EdgeInsets.only(bottom: 8),
                padding: const EdgeInsets.symmetric(
                  horizontal: 12,
                  vertical: 10,
                ),
                decoration: BoxDecoration(
                  color: c.surfaceSunk,
                  borderRadius: BorderRadius.circular(t.card),
                  border: Border.all(color: c.borderHairline),
                ),
                child: Row(
                  children: [
                    UiAvatar(
                      name: f.displayName.isNotEmpty ? f.displayName : f.handle,
                      size: 36,
                    ),
                    const SizedBox(width: 10),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            f.displayName.isNotEmpty
                                ? f.displayName
                                : '@${f.handle}',
                            style: UiType.textStyle(
                              13.5,
                              weight: FontWeight.w600,
                              color: c.textStrong,
                            ),
                          ),
                          Text(
                            '@${f.handle}  ·  Brain: ${f.brainId}',
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: UiType.textStyle(12, color: c.textMuted),
                          ),
                        ],
                      ),
                    ),
                  ],
                ),
              ),
        ],
      ),
    );
  }

  Widget _buildPostsTab(BuildContext context, UiColors c, UiTokens t) {
    final allPosts = [..._ownPosts, ..._friendPosts]
      ..sort((a, b) {
        final aTime = a.createdAt ?? DateTime.fromMillisecondsSinceEpoch(0);
        final bTime = b.createdAt ?? DateTime.fromMillisecondsSinceEpoch(0);
        return bTime.compareTo(aTime);
      });

    return SingleChildScrollView(
      padding: const EdgeInsets.all(20),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          // Post composer
          Container(
            padding: const EdgeInsets.all(14),
            decoration: BoxDecoration(
              color: c.surfaceSunk,
              borderRadius: BorderRadius.circular(t.card),
              border: Border.all(color: c.borderHairline),
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text(
                  'Share an update to your Brain Feed',
                  style: UiType.textStyle(
                    13,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
                const SizedBox(height: 8),
                _LabeledInput(
                  fieldKey: const ValueKey('personal-profile-post-title-input'),
                  label: 'Title (optional)',
                  controller: _postTitleCtrl,
                  hint: 'Headline…',
                ),
                const SizedBox(height: 8),
                _LabeledInput(
                  fieldKey: const ValueKey('personal-profile-post-text-input'),
                  label: 'Post',
                  controller: _postTextCtrl,
                  hint: 'Write a note, thought, or update for your friends…',
                  maxLines: 3,
                  onChanged: (_) => setState(() {}),
                ),
                const SizedBox(height: 10),
                Wrap(
                  spacing: 6,
                  runSpacing: 8,
                  crossAxisAlignment: WrapCrossAlignment.center,
                  children: [
                    Text(
                      'Audience:',
                      style: UiType.textStyle(12, color: c.textMuted),
                    ),
                    for (final vis in SocialPostVisibility.values)
                      ChoiceChip(
                        label: Text(
                          vis.label,
                          style: UiType.textStyle(
                            11.5,
                            weight: _draftVisibility == vis
                                ? FontWeight.w600
                                : FontWeight.w400,
                            color: _draftVisibility == vis
                                ? c.accent
                                : c.textMuted,
                          ),
                        ),
                        selected: _draftVisibility == vis,
                        onSelected: (_) =>
                            setState(() => _draftVisibility = vis),
                      ),
                    FilledButton.icon(
                      key: const ValueKey('personal-profile-publish-post-btn'),
                      onPressed:
                          _publishingPost ||
                              _postTextCtrl.text.trim().isEmpty ||
                              widget.profileClient == null
                          ? null
                          : _publishPost,
                      icon: Icon(LucideIcons.send, size: 13, color: c.onAccent),
                      label: Text(
                        _publishingPost ? 'Publishing…' : 'Publish',
                        style: UiType.textStyle(
                          12,
                          weight: FontWeight.w600,
                          color: c.onAccent,
                        ),
                      ),
                    ),
                  ],
                ),
              ],
            ),
          ),
          const SizedBox(height: 16),

          if (allPosts.isEmpty)
            Container(
              padding: const EdgeInsets.all(24),
              decoration: BoxDecoration(
                color: c.surfaceSunk,
                borderRadius: BorderRadius.circular(t.card),
                border: Border.all(color: c.borderHairline),
              ),
              child: Column(
                children: [
                  Icon(LucideIcons.newspaper, size: 28, color: c.textMuted),
                  const SizedBox(height: 8),
                  Text(
                    'No posts yet',
                    style: UiType.textStyle(
                      13.5,
                      weight: FontWeight.w600,
                      color: c.textStrong,
                    ),
                  ),
                  const SizedBox(height: 4),
                  Text(
                    'Posts you publish live in your own brain (`social.posts`) and are shared directly with the friends your audience admits.',
                    textAlign: TextAlign.center,
                    style: UiType.textStyle(12.5, color: c.textMuted),
                  ),
                ],
              ),
            )
          else
            for (final post in allPosts) _buildPostCard(c, t, post),
        ],
      ),
    );
  }

  Widget _buildPostCard(UiColors c, UiTokens t, SocialPostDto post) {
    final commentCtrl = _commentCtrls.putIfAbsent(
      post.id,
      TextEditingController.new,
    );
    final isOwn =
        post.authorBrainId == null ||
        post.authorBrainId == widget.session?.brainId;
    final authorLabel = isOwn
        ? (_profile.displayName.isNotEmpty ? _profile.displayName : post.author)
        : (post.authorDisplayName?.isNotEmpty == true
              ? post.authorDisplayName!
              : post.author);

    return Container(
      key: ValueKey('social-post:${post.id}'),
      margin: const EdgeInsets.only(bottom: 12),
      padding: const EdgeInsets.all(14),
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        borderRadius: BorderRadius.circular(t.card),
        border: Border.all(color: c.borderHairline),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              UiAvatar(
                name: authorLabel,
                imageUrl: isOwn && _profile.avatarUrl.isNotEmpty
                    ? _profile.avatarUrl
                    : null,
                size: 28,
              ),
              const SizedBox(width: 8),
              Expanded(
                child: Text(
                  authorLabel,
                  style: UiType.textStyle(
                    13,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
              ),
              Container(
                padding: const EdgeInsets.symmetric(horizontal: 7, vertical: 2),
                decoration: BoxDecoration(
                  color: c.surfaceCard,
                  borderRadius: BorderRadius.circular(99),
                  border: Border.all(color: c.borderHairline),
                ),
                child: Text(
                  post.visibility.label,
                  style: UiType.textStyle(11.5, color: c.textMuted),
                ),
              ),
            ],
          ),
          if (post.title != null && post.title!.isNotEmpty) ...[
            const SizedBox(height: 8),
            Text(
              post.title!,
              style: UiType.textStyle(
                14,
                weight: FontWeight.w600,
                color: c.textStrong,
              ),
            ),
          ],
          const SizedBox(height: 6),
          SelectableText(
            post.text,
            style: UiType.textStyle(13.5, color: c.textBody, height: 1.4),
          ),
          const SizedBox(height: 10),
          Row(
            children: [
              for (final emoji in const ['👍', '❤️', '🔥']) ...[
                InkWell(
                  onTap: () => unawaited(_toggleReaction(post, emoji)),
                  borderRadius: BorderRadius.circular(99),
                  child: Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 8,
                      vertical: 3,
                    ),
                    decoration: BoxDecoration(
                      color: c.surfaceCard,
                      borderRadius: BorderRadius.circular(99),
                      border: Border.all(color: c.borderHairline),
                    ),
                    child: Text(
                      '$emoji ${post.reactions.where((r) => r.kind == emoji).length}',
                      style: UiType.textStyle(11.5, color: c.textBody),
                    ),
                  ),
                ),
                const SizedBox(width: 6),
              ],
              const Spacer(),
              Text(
                '${post.comments.length} comment(s)',
                style: UiType.textStyle(11.5, color: c.textMuted),
              ),
            ],
          ),
          if (post.comments.isNotEmpty) ...[
            const SizedBox(height: 8),
            for (final comment in post.comments)
              Padding(
                padding: const EdgeInsets.only(top: 4),
                child: Text(
                  '${comment.author}: ${comment.text}',
                  style: UiType.textStyle(12, color: c.textBody),
                ),
              ),
          ],
          const SizedBox(height: 8),
          Row(
            children: [
              Expanded(
                child: TextField(
                  controller: commentCtrl,
                  style: UiType.textStyle(12.5, color: c.textStrong),
                  onSubmitted: (_) => unawaited(_submitComment(post)),
                  decoration: InputDecoration(
                    isDense: true,
                    hintText: 'Add a comment…',
                    hintStyle: UiType.textStyle(12.5, color: c.textSubtle),
                    contentPadding: const EdgeInsets.symmetric(
                      horizontal: 10,
                      vertical: 7,
                    ),
                    filled: true,
                    fillColor: c.surfaceCard,
                    border: OutlineInputBorder(
                      borderRadius: BorderRadius.circular(t.sm),
                      borderSide: BorderSide(color: c.borderHairline),
                    ),
                  ),
                ),
              ),
              const SizedBox(width: 6),
              IconButton(
                tooltip: 'Comment',
                onPressed: () => unawaited(_submitComment(post)),
                icon: Icon(LucideIcons.send, size: 14, color: c.accent),
              ),
            ],
          ),
        ],
      ),
    );
  }
}

class _TabPill extends StatelessWidget {
  const _TabPill({
    this.tabKey,
    required this.icon,
    required this.label,
    required this.selected,
    required this.onTap,
  });

  final Key? tabKey;
  final IconData icon;
  final String label;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final t = UiTokens.of(context);
    return InkWell(
      key: tabKey,
      onTap: onTap,
      borderRadius: BorderRadius.circular(t.button),
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
        decoration: BoxDecoration(
          color: selected ? c.accentTint : Colors.transparent,
          borderRadius: BorderRadius.circular(t.button),
          border: Border.all(
            color: selected
                ? c.accent.withValues(alpha: 0.4)
                : Colors.transparent,
          ),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(icon, size: 13, color: selected ? c.accent : c.textMuted),
            const SizedBox(width: 6),
            Text(
              label,
              style: UiType.textStyle(
                12,
                weight: selected ? FontWeight.w600 : FontWeight.w500,
                color: selected ? c.accent : c.textBody,
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _LabeledInput extends StatelessWidget {
  const _LabeledInput({
    this.fieldKey,
    required this.label,
    required this.controller,
    this.hint,
    this.prefixText,
    this.maxLines = 1,
    this.onChanged,
  });

  final Key? fieldKey;
  final String label;
  final TextEditingController controller;
  final String? hint;
  final String? prefixText;
  final int maxLines;
  final ValueChanged<String>? onChanged;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final t = UiTokens.of(context);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      mainAxisSize: MainAxisSize.min,
      children: [
        Text(
          label,
          style: UiType.textStyle(
            12,
            weight: FontWeight.w500,
            color: c.textMuted,
          ),
        ),
        const SizedBox(height: 5),
        TextField(
          key: fieldKey,
          controller: controller,
          maxLines: maxLines,
          onChanged: onChanged,
          style: UiType.textStyle(13, color: c.textStrong),
          decoration: InputDecoration(
            isDense: true,
            hintText: hint,
            prefixText: prefixText,
            hintStyle: UiType.textStyle(13, color: c.textSubtle),
            contentPadding: const EdgeInsets.symmetric(
              horizontal: 10,
              vertical: 9,
            ),
            filled: true,
            fillColor: c.surfaceSunk,
            border: OutlineInputBorder(
              borderRadius: BorderRadius.circular(t.sm),
              borderSide: BorderSide(color: c.borderInput),
            ),
          ),
        ),
      ],
    );
  }
}

class _InfoFactRow extends StatelessWidget {
  const _InfoFactRow({required this.label, required this.value});

  final String label;
  final String value;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 9),
      child: Row(
        children: [
          SizedBox(
            width: 140,
            child: Text(
              label,
              style: UiType.textStyle(12.5, color: c.textMuted),
            ),
          ),
          Expanded(
            child: SelectableText(
              value,
              style: UiType.textStyle(
                12.5,
                weight: FontWeight.w500,
                color: c.textStrong,
              ),
            ),
          ),
        ],
      ),
    );
  }
}
