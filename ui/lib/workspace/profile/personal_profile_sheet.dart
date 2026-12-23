import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../../src/core/io/picked_file_bytes.dart';
import '../friends/friends_client.dart';
import 'personal_profile_client.dart';

part 'personal_profile_sheet_actions.dart';
part 'personal_profile_sheet_friends_tab.dart';
part 'personal_profile_sheet_header.dart';
part 'personal_profile_sheet_overview_tab.dart';
part 'personal_profile_sheet_posts_tab.dart';
part 'personal_profile_sheet_widgets.dart';

enum PersonalProfileTab { overview, friends, posts }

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

  void _updateState(VoidCallback fn) => setState(fn);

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
            _buildHeroHeader(
              context,
              c,
              liveName: liveName,
              liveAvatar: liveAvatar,
              liveHandle: liveHandle,
              email: email,
              brainId: brainId,
              isGuest: isGuest,
            ),
            _buildTabBar(context, c),
            if (_statusBanner != null) _buildStatusBanner(c),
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
}
