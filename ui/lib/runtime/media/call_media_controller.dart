import 'dart:async';
import 'dart:typed_data';

import 'package:intochat_os_flutter_shell/runtime/errors/friendly_error_formatter.dart';
import 'package:intochat_os_flutter_shell/runtime/media/audio_out.dart';
import 'package:intochat_os_flutter_shell/runtime/media/call_audio_device_sync.dart';
import 'package:intochat_os_flutter_shell/runtime/media/livekit_call_bridge.dart';
import 'package:intochat_os_flutter_shell/runtime/media/mic_stream.dart';
import 'package:intochat_os_flutter_shell/runtime/media/talk_socket.dart';
import 'package:intochat_os_flutter_shell/runtime/media/voice_hardware_tester.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

typedef TalkSocketConnector = Future<TalkSocket> Function(
  Uri uri,
  Map<String, String> headers,
);

final class CallMediaController {
  CallMediaController({
    required this.client,
    MicStream? mic,
    AudioOut? audioOut,
    LiveKitCallBridge? liveKit,
    TalkSocketConnector? connectTalk,
    Duration deviceChangeDebounce = const Duration(milliseconds: 250),
    Duration micTestLevelThrottle = const Duration(milliseconds: 100),
  }) : _mic = mic ?? RecordMicStream(),
       _out = audioOut ?? AudioPlayersAudioOut(),
       _liveKit = liveKit ?? LiveKitCallBridge(),
       _connectTalk =
           connectTalk ??
           ((uri, headers) => WsTalkSocket.connect(uri, headers: headers)) {
    _tester = VoiceHardwareTester(
      client: client,
      mic: _mic,
      audioOut: _out,
      levelThrottle: micTestLevelThrottle,
    );
    _deviceSync = CallAudioDeviceSync(
      client: client,
      mic: _mic,
      liveKit: _liveKit,
      debounce: deviceChangeDebounce,
      onHotSwap: _handleHardwareDeviceChangeLocked,
    );
  }

  static const int _replySampleRate = 24000;
  static const String defaultDeviceLabel =
      CallAudioDeviceSync.defaultDeviceLabel;

  final KernelClient client;
  final MicStream _mic;
  final AudioOut _out;
  final LiveKitCallBridge _liveKit;
  final TalkSocketConnector _connectTalk;
  late final VoiceHardwareTester _tester;
  late final CallAudioDeviceSync _deviceSync;

  TalkSocket? _socket;
  StreamSubscription<TalkSocketEvent>? _eventsSub;
  StreamSubscription<Uint8List>? _audioSub;
  StreamSubscription<Uint8List>? _micSub;

  bool _micMuted = false;
  bool _cameraOn = false;
  bool _screenSharing = false;
  String _selectedMic = defaultDeviceLabel;
  String _selectedSpeaker = defaultDeviceLabel;
  String? _activeRoomId;
  int _micStreamGen = 0;
  final StringBuffer _replyBuffer = StringBuffer();

  String get selectedMic => _selectedMic;
  String get selectedSpeaker => _selectedSpeaker;
  bool get isMicMuted => _micMuted;

  Future<void> syncDevicesToCallsScreen() =>
      _syncDevicesTo('calls', 'calls.screen.sync-devices');

  Future<void> syncDevicesToSettingsScreen() =>
      _syncDevicesTo('settings', 'settings.voice.sync-devices');

  Future<void> _syncDevicesTo(String appId, String signal) async {
    await _deviceSync.dispatchToScreen(
      appId: appId,
      signal: signal,
      devices: await _deviceSync.enumerateDevices(),
      selectedMic: _selectedMic,
      selectedSpeaker: _selectedSpeaker,
    );
  }

  Future<void> _handleHardwareDeviceChangeLocked(
    AudioDeviceSnapshot devices,
  ) async {
    final inActiveCall = _socket != null || _liveKit.isConnected;
    if (inActiveCall &&
        _selectedMic.toLowerCase() != defaultDeviceLabel.toLowerCase() &&
        !devices.mics.any(
          (m) => m.toLowerCase() == _selectedMic.toLowerCase(),
        )) {
      final missingMic = _selectedMic;
      await _fallbackMicToDefaultLocked(
        'Microphone "$missingMic" was disconnected. Switched to $defaultDeviceLabel.',
        devices: devices,
      );
      return;
    }
    await _deviceSync.syncBothScreens(
      devices: devices,
      selectedMic: _selectedMic,
      selectedSpeaker: _selectedSpeaker,
    );
  }

  Future<void> handleScreenCommand(String appId, UiCommand cmd) async {
    final normApp = appId.trim().toLowerCase();
    final sig = cmd.signal.trim().toLowerCase();
    if (normApp == 'ino' && sig == 'chat.screen.toggle-voice') {
      await _tester.toggleChatDictation(selectedMic: _selectedMic);
      return;
    }
    if (normApp == 'settings') {
      await _handleSettingsCommand(sig, cmd.value);
      return;
    }
    if (normApp != 'calls') return;

    switch (sig) {
      case 'calls.screen.start-assistant':
        await startAssistantVoiceCall();
      case 'calls.screen.join':
        final room = cmd.value?.trim().isNotEmpty == true
            ? cmd.value!.trim()
            : 'huddle';
        await joinGroupRoom(room);
      case 'calls.screen.leave':
        await endCall();
      case 'calls.screen.toggle-mute':
        _micMuted = !_micMuted;
        if (_liveKit.isConnected) await _liveKit.setMicEnabled(!_micMuted);
      case 'calls.screen.toggle-camera':
        _cameraOn = !_cameraOn;
        if (_liveKit.isConnected) await _liveKit.setCameraEnabled(_cameraOn);
      case 'calls.screen.toggle-share':
        _screenSharing = !_screenSharing;
        if (_liveKit.isConnected) {
          await _liveKit.setScreenShareEnabled(_screenSharing);
        }
      case 'calls.screen.toggle-device-picker':
        unawaited(syncDevicesToCallsScreen());
      case 'calls.screen.select-mic':
        await selectMicrophone(cmd.value, originApp: 'calls');
      case 'calls.screen.select-speaker':
        await selectSpeaker(cmd.value, originApp: 'calls');
      case 'calls.screen.barge-in':
        interruptAssistant();
    }
  }

  Future<void> _handleSettingsCommand(String sig, String? value) async {
    switch (sig) {
      case 'settings.select-pane' || 'settings.open':
        final pane = (value ?? '').trim().toLowerCase();
        if (pane == 'voice' || pane == 'audio' || pane == 'calls') {
          await syncDevicesToSettingsScreen();
        }
      case 'settings.voice.select-mic':
        await selectMicrophone(value, originApp: 'settings');
      case 'settings.voice.select-speaker':
        await selectSpeaker(value, originApp: 'settings');
      case 'settings.voice.toggle-mic-test':
        await _deviceSync.enqueueSerialized(
          () => _tester.toggleMicTest(selectedMic: _selectedMic),
        );
      case 'settings.voice.test-speaker':
        await _deviceSync.enqueueSerialized(
          () => _tester.playSpeakerTestTone(
            selectedSpeaker: _selectedSpeaker,
            keepAudioOutRunning: _socket != null,
          ),
        );
    }
  }

  Future<void> selectMicrophone(
    String? deviceLabel, {
    String originApp = 'calls',
  }) async {
    final next = CallAudioDeviceSync.normalizeLabel(deviceLabel);
    await _deviceSync.enqueueSerialized(() async {
      _selectedMic = next;
      if (_tester.isMicTestActive) {
        await _tester.startMicTest(selectedMic: _selectedMic);
      }
      if (_socket != null) {
        await _rebindWebSocketMicLocked(_selectedMic);
      } else if (_liveKit.isConnected) {
        final ok = await _liveKit.selectAudioInput(_selectedMic);
        if (!ok &&
            _selectedMic.toLowerCase() != defaultDeviceLabel.toLowerCase()) {
          await _fallbackMicToDefaultLocked(
            'Could not switch to microphone "$_selectedMic". Using $defaultDeviceLabel.',
          );
          return;
        }
        await _liveKit.setMicEnabled(!_micMuted);
      }
      final devices = await _deviceSync.enumerateDevices();
      await _deviceSync.syncBothScreens(
        devices: devices,
        selectedMic: _selectedMic,
        selectedSpeaker: _selectedSpeaker,
        excludeApp: originApp,
      );
    });
  }

  Future<void> selectSpeaker(
    String? deviceLabel, {
    String originApp = 'calls',
  }) async {
    final next = CallAudioDeviceSync.normalizeLabel(deviceLabel);
    await _deviceSync.enqueueSerialized(() async {
      _selectedSpeaker = next;
      final routeResult = _liveKit.isConnected
          ? await _liveKit.selectAudioOutput(_selectedSpeaker)
          : await _out.selectOutputDevice(_selectedSpeaker);
      if (routeResult.notice != null &&
          (_socket != null || _liveKit.isConnected)) {
        await _deviceSync.syncMediaState(
          phase: 'live',
          notice: routeResult.notice,
          selectedSpeaker: _selectedSpeaker,
        );
      }
      final devices = await _deviceSync.enumerateDevices();
      await _deviceSync.syncBothScreens(
        devices: devices,
        selectedMic: _selectedMic,
        selectedSpeaker: _selectedSpeaker,
        excludeApp: originApp,
      );
    });
  }

  Future<void> _rebindWebSocketMicLocked(
    String deviceLabel, {
    bool allowFallback = true,
  }) async {
    final gen = ++_micStreamGen;
    await _micSub?.cancel();
    _micSub = null;
    await _mic.stop();
    if (_socket == null || gen != _micStreamGen) return;
    try {
      final micFrames = await _mic.start(deviceLabel: deviceLabel);
      if (_socket == null || gen != _micStreamGen) {
        await _mic.stop();
        return;
      }
      _attachWebSocketMicListener(micFrames, gen);
    } catch (_) {
      if (!allowFallback) return;
      if (deviceLabel.toLowerCase() != defaultDeviceLabel.toLowerCase()) {
        await _fallbackMicToDefaultLocked(
          'Microphone "$deviceLabel" is unavailable. Switched to $defaultDeviceLabel.',
        );
      } else {
        await _deviceSync.syncMediaState(
          phase: 'live',
          notice: 'Microphone input failed. Check your OS audio permissions.',
        );
      }
    }
  }

  void _attachWebSocketMicListener(Stream<Uint8List> micFrames, int gen) {
    void onDisconnect() {
      if (gen != _micStreamGen || _socket == null) return;
      final failedMic = _selectedMic;
      unawaited(
        _deviceSync.enqueueSerialized(() async {
          if (gen != _micStreamGen || _socket == null) return;
          await _fallbackMicToDefaultLocked(
            'Microphone "$failedMic" disconnected. Switched to $defaultDeviceLabel.',
          );
        }),
      );
    }

    _micSub = micFrames.listen(
      (Uint8List pcm) {
        if (gen == _micStreamGen && !_micMuted) _socket?.sendAudio(pcm);
      },
      onError: (_) => onDisconnect(),
      onDone: onDisconnect,
    );
  }

  Future<void> _fallbackMicToDefaultLocked(
    String notice, {
    AudioDeviceSnapshot? devices,
  }) async {
    _selectedMic = defaultDeviceLabel;
    if (_socket != null) {
      await _rebindWebSocketMicLocked(defaultDeviceLabel, allowFallback: false);
    } else if (_liveKit.isConnected) {
      await _liveKit.selectAudioInput(defaultDeviceLabel);
      await _liveKit.setMicEnabled(!_micMuted);
    }

    final refreshed = devices ?? await _deviceSync.enumerateDevices();
    await Future.wait([
      _deviceSync.syncBothScreens(
        devices: refreshed,
        selectedMic: defaultDeviceLabel,
        selectedSpeaker: _selectedSpeaker,
      ),
      _deviceSync.syncMediaState(
        phase: 'live',
        notice: notice,
        selectedMic: defaultDeviceLabel,
      ),
    ]);
  }

  Future<void> startAssistantVoiceCall({String conversationId = 'main'}) =>
      _startCallSession(
        roomId: 'assistant',
        conversationId: conversationId,
        mode: 'auto',
        videoEnabled: false,
        wsEngineLabel: 'Full-Duplex Voice',
        errorAction: 'start the voice call',
        fallbackUnavailable: 'No voice provider is configured. Add an OpenAI API key in Settings › AI Providers or download local Voice Models in Settings › Voice & Calls.',
      );

  Future<void> joinGroupRoom(String roomId, {bool videoEnabled = false}) =>
      _startCallSession(
        roomId: roomId,
        conversationId: roomId,
        mode: 'peer',
        videoEnabled: videoEnabled,
        includeRoomId: true,
        wsEngineLabel: 'Direct Voice',
        errorAction: 'join the call',
        fallbackUnavailable: 'Group room transport is not configured.',
      );

  Future<void> _startCallSession({
    required String roomId,
    required String conversationId,
    required String mode,
    required bool videoEnabled,
    required String wsEngineLabel,
    required String errorAction,
    required String fallbackUnavailable,
    bool includeRoomId = false,
  }) async {
    await _teardownActiveSession();
    _activeRoomId = roomId;
    _micMuted = false;
    _cameraOn = videoEnabled;
    await _deviceSync.syncMediaState(
      phase: 'connecting',
      agentPhase: 'listening',
    );
    try {
      final plan = await client.postJson('/ai/calls/start', {
        'conversationId': conversationId,
        'mode': mode,
        'includeIno': true,
        if (includeRoomId) 'roomId': roomId,
        'videoEnabled': videoEnabled,
      });
      final kind = (plan['kind'] ?? '').toString().toLowerCase();
      if (kind == 'websocket_talk') {
        final wsPath = (plan['webSocketUrl'] ?? '').toString();
        if (wsPath.isEmpty) {
          await _deviceSync.syncMediaState(
            phase: 'idle',
            error: "Couldn't start the voice call. The voice service isn't ready yet. Try again.",
          );
          return;
        }
        await _connectTalkWebSocket(wsPath, engineLabel: wsEngineLabel);
        return;
      }
      if (kind == 'peer_room') {
        final resolvedRoom = (plan['roomId'] ?? roomId).toString();
        final resolvedConv = includeRoomId ? resolvedRoom : conversationId;
        await _connectLiveKitRoom(
          resolvedRoom,
          resolvedConv,
          videoEnabled: videoEnabled,
        );
        return;
      }
      final reason = (plan['unavailableReason'] ?? fallbackUnavailable)
          .toString();
      await _deviceSync.syncMediaState(phase: 'idle', error: reason);
    } catch (e) {
      await _deviceSync.syncMediaState(
        phase: 'idle',
        error: FriendlyErrorFormatter.format(
          e,
          action: errorAction,
          nothingChanged: false,
        ).summary,
      );
    }
  }

  Future<void> _connectTalkWebSocket(
    String wsPath, {
    required String engineLabel,
  }) async {
    await _tester.stopMicTest();
    final uri = client.resolveWsUri(wsPath);
    final socket = await _connectTalk(uri, client.wsAuthHeaders());
    _socket = socket;
    await _out.start(_replySampleRate, deviceLabel: _selectedSpeaker);

    _eventsSub = socket.events.listen(
      _onTalkEvent,
      onError: (Object err) => unawaited(
        _deviceSync.syncMediaState(
          phase: 'idle',
          error: FriendlyErrorFormatter.format(
            err,
            action: 'keep the voice call connected',
            nothingChanged: false,
          ).summary,
        ),
      ),
      onDone: () => unawaited(_deviceSync.syncMediaState(phase: 'idle')),
    );
    _audioSub = socket.audio.listen(_out.push);

    final gen = ++_micStreamGen;
    try {
      _attachWebSocketMicListener(
        await _mic.start(deviceLabel: _selectedMic),
        gen,
      );
    } catch (_) {
      if (_selectedMic.toLowerCase() == defaultDeviceLabel.toLowerCase()) {
        rethrow;
      }
      await _fallbackMicToDefaultLocked(
        'Microphone "$_selectedMic" was unavailable. Switched to $defaultDeviceLabel.',
      );
    }

    await _deviceSync.syncMediaState(
      phase: 'live',
      agentPhase: 'listening',
      engine: engineLabel,
    );
  }

  Future<void> _connectLiveKitRoom(
    String roomId,
    String conversationId, {
    required bool videoEnabled,
  }) async {
    await _tester.stopMicTest();
    final join = await client.postJson('/ai/calls/join', {
      'roomId': roomId,
      'conversationId': conversationId,
      'includeIno': true,
    });
    final serverUrl = (join['serverUrl'] ?? '').toString().trim();
    final token = (join['token'] ?? '').toString().trim();
    if (serverUrl.isEmpty || token.isEmpty || !serverUrl.startsWith('ws')) {
      await _deviceSync.syncMediaState(
        phase: 'live',
        agentPhase: 'listening',
        engine: 'P2P Signaling Ready',
      );
      return;
    }

    await _liveKit.connect(
      serverUrl: serverUrl,
      token: token,
      enableVideo: videoEnabled,
      selectedMic: _selectedMic,
      selectedSpeaker: _selectedSpeaker,
      startMuted: _micMuted,
      onParticipants: (names) => unawaited(
        _deviceSync.syncMediaState(
          phase: 'live',
          engine: 'LiveKit E2EE',
          participants: names,
        ),
      ),
      onTranscript: (speaker, text) =>
          unawaited(_deviceSync.appendTranscript(speaker, text)),
      onAgentPhase: (phase) => unawaited(
        _deviceSync.syncMediaState(phase: 'live', agentPhase: phase),
      ),
      onError: (msg) =>
          unawaited(_deviceSync.syncMediaState(phase: 'live', error: msg)),
      onAudioInterrupted: (_) => unawaited(
        _deviceSync.enqueueSerialized(() async {
          if (!_liveKit.isConnected) return;
          await _fallbackMicToDefaultLocked(
            'Microphone "$_selectedMic" was interrupted. Switched to $defaultDeviceLabel.',
          );
        }),
      ),
    );
    await _deviceSync.syncMediaState(
      phase: 'live',
      agentPhase: 'listening',
      engine: 'LiveKit E2EE',
    );
  }

  void _onTalkEvent(TalkSocketEvent event) {
    switch (event) {
      case TalkStateSocketEvent(:final state):
        if (state == 'listening' && _replyBuffer.isNotEmpty) {
          final full = _replyBuffer.toString().trim();
          _replyBuffer.clear();
          if (full.isNotEmpty) {
            unawaited(_deviceSync.appendTranscript('Assistant', full));
          }
        }
        unawaited(_deviceSync.syncMediaState(phase: 'live', agentPhase: state));
      case TalkHeardSocketEvent(:final text):
        unawaited(_deviceSync.appendTranscript('You', text));
      case TalkReplySocketEvent(:final delta):
        _replyBuffer.write(delta);
      case TalkCancelSocketEvent():
        _out.flush();
        _replyBuffer.clear();
        unawaited(
          _deviceSync.syncMediaState(phase: 'live', agentPhase: 'listening'),
        );
      case TalkErrorSocketEvent(
        :final message,
        :final code,
        :final fallback,
        :final utilizationRatio,
        :final resetAt,
        :final periodKey,
      ):
        unawaited(
          _deviceSync.syncMediaState(
            phase: 'live',
            error: message,
            quotaCode: code,
            fallback: fallback,
            utilizationRatio: utilizationRatio,
            resetAt: resetAt,
            periodKey: periodKey,
          ),
        );
    }
  }

  void interruptAssistant() {
    _out.flush();
    _socket?.sendControl('barge_in');
    if (_liveKit.isConnected) unawaited(_liveKit.sendInterrupt());
  }

  Future<void> endCall() async {
    final room = _activeRoomId;
    await _teardownActiveSession();
    if (room != null && room.isNotEmpty && room != 'assistant') {
      try {
        await client.postJson('/ai/calls/leave', {'roomId': room});
      } catch (_) {}
    }
    await _deviceSync.syncMediaState(
      phase: 'idle',
      agentPhase: 'listening',
      engine: '',
    );
  }

  Future<void> _teardownActiveSession() async {
    _micStreamGen++;
    _activeRoomId = null;
    _replyBuffer.clear();
    await _micSub?.cancel();
    _micSub = null;
    await _audioSub?.cancel();
    _audioSub = null;
    await _eventsSub?.cancel();
    _eventsSub = null;
    await _mic.stop();
    await _out.stop();
    final socket = _socket;
    _socket = null;
    if (socket != null) await socket.close();
    await _liveKit.disconnect();
  }

  Future<void> dispose() async {
    await _deviceSync.dispose();
    await _tester.dispose();
    await _teardownActiveSession();
  }
}
