part of 'brain_session_controller.dart';

extension BrainSessionSyncExtension on BrainSessionController {
  void _subscribeSettings(int epoch) {
    unawaited(_readSettings(epoch));
    if (!hasNodeWatch) return;
    _settingsSub?.cancel();
    _settingsSub = watchNode('os.settings', 'settings').listen((_) {
      if (!_disposed && epoch == _epoch) {
        unawaited(_readSettings(epoch));
        unawaited(reloadDesktop());
      }
    }, onError: (Object _) {});
  }

  Future<void> _readSettings(int epoch) async {
    if (_readContractOverride == null && _client == null) return;
    var on = false;
    try {
      final settings = await readContract(
        BrainSessionController._settingsContract,
        'settings',
        'Read',
      );
      final variables = settings?['variables'];
      on =
          variables is List &&
          variables.any(
            (v) =>
                v is Map &&
                v['key'] == 'ino.smart' &&
                '${v['value']}'.toLowerCase() == 'on',
          );
      if (settings != null) {
        preferences.applySettingsJson(settings);
      }
      final settingsName = (settings?['displayName'] as String?)?.trim();
      if (settingsName != null &&
          settingsName.isNotEmpty &&
          settingsName != 'User' &&
          (_profileDisplayName == null || _profileDisplayName!.isEmpty)) {
        _profileDisplayName = settingsName;
        if (_client != null) {
          _client.displayName = settingsName;
        }
        _notify();
      }
    } catch (_) {
      on = false;
    }
    if (_disposed || epoch != _epoch) return;
    if (on == _smart) return;
    _smart = on;
    if (!on) {
      _presenceState = null;
      if (_client == null) _unreadNotifications = 0;
      unawaited(_presenceSub?.cancel());
      _presenceSub = null;
      _presenceReopen?.cancel();
      _presenceReopen = null;
      _notify();
      return;
    }
    _notify();
    _subscribePresence(epoch);
    unawaited(_readPresence(epoch));
  }

  void _subscribePresence(int epoch) {
    _presenceSub?.cancel();
    _presenceSub = null;
    if (!hasNodeWatch) return;
    _presenceSub = watchNode('ino.presence', 'ino/presence').listen(
      (_) {
        if (!_disposed && epoch == _epoch) unawaited(_readPresence(epoch));
      },
      onError: (Object _) => _presenceDropped(epoch),
      onDone: () => _presenceDropped(epoch),
    );
  }

  void _presenceDropped(int epoch) {
    if (_disposed || epoch != _epoch || !_smart) return;
    _presenceController.add(
      const Presence(state: PresenceState.disconnected, revision: -1),
    );
    _presenceState = PresenceState.disconnected;
    _notify();
    _presenceReopen ??= Timer(reconnectDelay, () {
      _presenceReopen = null;
      if (_disposed || epoch != _epoch || !_smart) return;
      _subscribePresence(epoch);
      unawaited(_readPresence(epoch));
    });
  }

  Future<void> _readPresence(int epoch) async {
    try {
      final json = await readContract(
        BrainSessionController._presenceContract,
        'ino/presence',
        'Read',
      );
      if (json == null || _disposed || epoch != _epoch || !_smart) return;
      final presence = Presence.fromJson(json);
      _presenceController.add(presence);
      _presenceState = presence.state;
      _notify();
    } catch (_) {}
    await _readApprovals(epoch);
  }

  Future<void> _readApprovals(int epoch) async {
    var count = 0;
    try {
      final reply = await readContract(
        BrainSessionController._approvalsContract,
        'approvals/index',
        'Pending',
      );
      final pending = reply?['value'];
      count = pending is List ? pending.length : 0;
    } catch (_) {
      count = 0;
    }
    if (!_disposed && epoch == _epoch && _smart && _client == null) {
      _unreadNotifications = count;
      _notify();
    }
  }

  void _subscribeProfile(int epoch) {
    unawaited(refreshPersonalProfile());
    _profileSub?.cancel();
    _profileSub = null;
    if (_watchSignalOverride == null &&
        (_client == null || !_client.grpcLive)) {
      return;
    }
    try {
      _profileSub =
          watchSignal(
            BrainSessionController._profileContract,
            'profile',
            'os.profile.changed',
          ).listen((_) {
            if (!_disposed && epoch == _epoch) {
              unawaited(refreshPersonalProfile());
            }
          }, onError: (Object _) {});
    } catch (_) {}
  }

  Future<void> refreshPersonalProfile() async {
    if (_readContractOverride == null &&
        _callNeuronOverride == null &&
        _client == null) {
      return;
    }
    final epoch = _epoch;
    try {
      final raw = await callNeuron(
        BrainSessionController._profileContract,
        'profile',
        'Read',
        const [],
      );
      if (_disposed || epoch != _epoch || raw == null) return;
      final inner = (raw['value'] is Map)
          ? Map<String, dynamic>.from(raw['value'] as Map)
          : raw;
      final name = (inner['displayName'] as String?)?.trim();
      final avatar = (inner['avatarUrl'] as String?)?.trim();
      final handle = (inner['handle'] as String?)?.trim();
      final rawBio = (inner['bio'] as String?) ?? '';
      final rawPinned = (inner['pinnedApps'] is List)
          ? [
              for (final p in inner['pinnedApps'] as List)
                if (p is String) p,
            ]
          : const <String>[];
      final sessionName = _client?.displayName?.trim();
      final sessionAvatar = _client?.avatarUrl?.trim();
      final shouldSeedName =
          (name == null || name.isEmpty || name == 'User') &&
          sessionName != null &&
          sessionName.isNotEmpty &&
          !sessionName.startsWith('ext-') &&
          !sessionName.startsWith('try-');
      final shouldSeedAvatar =
          (avatar == null || avatar.isEmpty) &&
          sessionAvatar != null &&
          sessionAvatar.isNotEmpty;
      if (shouldSeedName || shouldSeedAvatar) {
        final seededName = shouldSeedName ? sessionName : (name ?? 'User');
        final seededAvatar = shouldSeedAvatar ? sessionAvatar : (avatar ?? '');
        try {
          await callNeuron(
            BrainSessionController._profileContract,
            'profile',
            'UpdateProfile',
            [handle ?? 'user', seededName, rawBio, rawPinned, seededAvatar],
          );
        } catch (_) {}
        if (shouldSeedName) {
          _profileDisplayName = seededName;
        }
        if (shouldSeedAvatar) {
          _profileAvatarUrl = seededAvatar;
        }
        if (handle != null && handle.isNotEmpty) {
          _profileHandle = handle;
        }
        _notify();
        return;
      }

      var changed = false;
      if (name != null &&
          name.isNotEmpty &&
          name != 'User' &&
          name != _profileDisplayName) {
        _profileDisplayName = name;
        if (_client != null) _client.displayName = name;
        changed = true;
      }
      if (avatar != null && avatar.isNotEmpty && avatar != _profileAvatarUrl) {
        _profileAvatarUrl = avatar;
        if (_client != null) _client.avatarUrl = avatar;
        changed = true;
      }
      if (handle != null && handle.isNotEmpty && handle != _profileHandle) {
        _profileHandle = handle;
        changed = true;
      }
      if (changed) _notify();
    } catch (_) {}
  }
}
