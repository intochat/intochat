part of 'personal_profile_sheet.dart';

extension _PersonalProfileSheetActions on _PersonalProfileSheetState {
  Future<void> _loadAll() async {
    _updateState(() => _loading = true);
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

    _updateState(() {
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
      if (bytes.length > _PersonalProfileSheetState._maxInlineAvatarBytes) {
        _updateState(() {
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
      _updateState(() {
        _avatarUrlCtrl.text = dataUri;
        _statusBanner = 'Photo staged. Click "Save profile" to apply.';
        _statusIsError = false;
      });
    } catch (e) {
      if (!mounted) return;
      _updateState(() {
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
      _updateState(() {
        _statusBanner = 'Display name cannot be empty.';
        _statusIsError = true;
      });
      return;
    }
    if (cleanHandle.isEmpty) {
      _updateState(() {
        _statusBanner = 'Handle cannot be empty.';
        _statusIsError = true;
      });
      return;
    }

    _updateState(() {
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
      _updateState(() {
        _profile = updated;
        _savingProfile = false;
        _statusBanner =
            'Saved profile: ${updated.displayName} (@${updated.handle}).';
        _statusIsError = false;
      });
    } catch (e) {
      if (!mounted) return;
      _updateState(() {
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
    _updateState(() {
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
      _updateState(() {
        _ownPosts = refreshed;
        _postTitleCtrl.clear();
        _postTextCtrl.clear();
        _publishingPost = false;
        _statusBanner = 'Post published to ${_draftVisibility.label}.';
        _statusIsError = false;
      });
    } catch (e) {
      if (!mounted) return;
      _updateState(() {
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
}
