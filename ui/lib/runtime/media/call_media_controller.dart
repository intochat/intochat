import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:intochat_os_flutter_shell/runtime/errors/friendly_error_formatter.dart';
import 'package:intochat_os_flutter_shell/runtime/media/audio_out.dart';
import 'package:intochat_os_flutter_shell/runtime/media/livekit_call_bridge.dart';
import 'package:intochat_os_flutter_shell/runtime/media/mic_stream.dart';
import 'package:intochat_os_flutter_shell/runtime/media/talk_socket.dart';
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
    this.listNativeDevices,
  }) : _mic = mic ?? RecordMicStream(),
       _out = audioOut ?? AudioPlayersAudioOut(),
       _liveKit = liveKit ?? LiveKitCallBridge(),
       _hasCustomLiveKit = liveKit != null,
       _connectTalk =
           connectTalk ??
           ((uri, headers) => WsTalkSocket.connect(uri, headers: headers));

  static const int _replySampleRate = 24000;
  static const int _maxDictationPcmBytes = 5 * 1024 * 1024;

  final KernelClient client;
  final MicStream _mic;
  final AudioOut _out;
  final LiveKitCallBridge _liveKit;
  final bool _hasCustomLiveKit;
  final Future<Map<String, List<String>>?> Function()? listNativeDevices;
  final TalkSocketConnector _connectTalk;

  TalkSocket? _socket;
  StreamSubscription<TalkSocketEvent>? _eventsSub;
  StreamSubscription<Uint8List>? _audioSub;
  StreamSubscription<Uint8List>? _micSub;
  StreamSubscription<Uint8List>? _dictationSub;
  final BytesBuilder _dictationPcm = BytesBuilder(copy: false);

  bool _micMuted = false;
  bool _cameraOn = false;
  bool _screenSharing = false;
  bool _dictating = false;
  bool _switchingMic = false;
  String? _selectedMic;
  String? _selectedSpeaker;
  String? _selectedCamera;
  String? _activeRoomId;
  Timer? _replyFlushTimer;
  final StringBuffer _replyBuffer = StringBuffer();

  Future<void> syncDevicesToCallsScreen() async {
    try {
      Map<String, List<String>>? native;
      try {
        native =
            await (listNativeDevices ??
                    (_hasCustomLiveKit
                        ? null
                        : LiveKitCallBridge.readMacOsNativeDevices))
                ?.call();
      } catch (_) {}

      final mics = native?['mics'] ?? await _mic.listInputDevices();
      var speakers = native?['speakers'];
      var cameras = native?['cameras'];
      if (speakers == null || cameras == null) {
        final dev = await _liveKit.enumerateAllDevices();
        speakers ??= dev.outputs;
        cameras ??= dev.cameras;
      }

      await client.dispatchScreenAct(
        appId: 'calls',
        target: '.',
        signal: 'calls.screen.sync-devices',
        value: jsonEncode({
          'mics': mics,
          'speakers': speakers,
          'cameras': cameras,
        }),
      );
    } catch (_) {}
  }

  Future<void> handleScreenCommand(String appId, UiCommand cmd) async {
    final normApp = appId.trim().toLowerCase();
    final sig = cmd.signal.trim().toLowerCase();
    if (normApp == 'ino' && sig == 'chat.screen.toggle-voice') {
      await _toggleChatDictation();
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
      case 'calls.screen.toggle-device-picker':
        unawaited(syncDevicesToCallsScreen());
      case 'calls.screen.toggle-mute':
        _micMuted = !_micMuted;
        if (_liveKit.isConnected) {
          await _liveKit.setMicEnabled(!_micMuted);
        }
      case 'calls.screen.toggle-camera':
        _cameraOn = !_cameraOn;
        if (_liveKit.isConnected) {
          await _liveKit.setCameraEnabled(_cameraOn);
        }
      case 'calls.screen.toggle-share':
        _screenSharing = !_screenSharing;
        if (_liveKit.isConnected) {
          await _liveKit.setScreenShareEnabled(_screenSharing);
        }
      case 'calls.screen.select-mic':
        await _selectMic(cmd.value?.trim());
      case 'calls.screen.select-speaker':
        await _selectSpeaker(cmd.value?.trim());
      case 'calls.screen.select-camera':
        await _selectCamera(cmd.value?.trim());
      case 'calls.screen.barge-in':
        interruptAssistant();
    }
  }

  Future<void> _selectMic(String? label) async {
    _selectedMic = label;
    if (_liveKit.isConnected) {
      await _liveKit.selectAudioInput(label);
    }
    if (_socket == null || _switchingMic) return;
    _switchingMic = true;
    try {
      await _mic.stop();
      await _micSub?.cancel();
      _micSub = null;
      final frames = await _mic.start(deviceLabel: _selectedMic);
      if (_socket == null) {
        await _mic.stop();
        return;
      }
      _micSub = frames.listen((Uint8List pcm) {
        if (!_micMuted) {
          _socket?.sendAudio(pcm);
        }
      });
    } catch (_) {
    } finally {
      _switchingMic = false;
    }
  }

  Future<void> _selectSpeaker(String? label) async {
    _selectedSpeaker = label;
    await _liveKit.selectAudioOutput(_selectedSpeaker);
  }

  Future<void> _selectCamera(String? label) async {
    _selectedCamera = label;
    if (_liveKit.isConnected) {
      await _liveKit.selectVideoInput(_selectedCamera);
    }
  }

  Future<void> startAssistantVoiceCall({String conversationId = 'main'}) async {
    await _teardownActiveSession();
    _activeRoomId = 'assistant';
    _micMuted = false;
    await _syncMediaState(phase: 'connecting', agentPhase: 'listening');

    try {
      final plan = await client.postJson('/ai/calls/start', {
        'conversationId': conversationId,
        'mode': 'auto',
        'includeIno': true,
        'videoEnabled': false,
      });
      final kind = (plan['kind'] ?? '').toString().toLowerCase();
      if (kind == 'websocket_talk') {
        final wsPath = (plan['webSocketUrl'] ?? '').toString();
        if (wsPath.isEmpty) {
          await _syncMediaState(
            phase: 'idle',
            error: "Couldn't start the voice call. The voice service isn't ready yet. Try again.",
          );
          return;
        }
        await _connectTalkWebSocket(wsPath, engineLabel: 'Full-Duplex Voice');
        return;
      }

      if (kind == 'peer_room') {
        final roomId = (plan['roomId'] ?? 'assistant').toString();
        await _connectLiveKitRoom(roomId, conversationId, videoEnabled: false);
        return;
      }

      final reason =
          (plan['unavailableReason'] ??
                  'No voice provider is configured. Add an OpenAI API key in Settings › AI Providers or download local Voice Models in Settings › Voice & Calls.')
              .toString();
      await _syncMediaState(phase: 'idle', error: reason);
    } catch (e) {
      await _syncMediaState(
        phase: 'idle',
        error: FriendlyErrorFormatter.format(
          e,
          action: 'start the voice call',
          nothingChanged: false,
        ).summary,
      );
    }
  }

  Future<void> joinGroupRoom(String roomId, {bool videoEnabled = false}) async {
    await _teardownActiveSession();
    _activeRoomId = roomId;
    _micMuted = false;
    _cameraOn = videoEnabled;
    await _syncMediaState(phase: 'connecting', agentPhase: 'listening');

    try {
      final plan = await client.postJson('/ai/calls/start', {
        'conversationId': roomId,
        'mode': 'peer',
        'includeIno': true,
        'roomId': roomId,
        'videoEnabled': videoEnabled,
      });
      final kind = (plan['kind'] ?? '').toString().toLowerCase();
      if (kind == 'peer_room') {
        final resolvedRoom = (plan['roomId'] ?? roomId).toString();
        await _connectLiveKitRoom(
          resolvedRoom,
          resolvedRoom,
          videoEnabled: videoEnabled,
        );
        return;
      }
      if (kind == 'websocket_talk') {
        final wsPath = (plan['webSocketUrl'] ?? '').toString();
        await _connectTalkWebSocket(wsPath, engineLabel: 'Direct Voice');
        return;
      }
      final reason =
          (plan['unavailableReason'] ??
                  'Group room transport is not configured.')
              .toString();
      await _syncMediaState(phase: 'idle', error: reason);
    } catch (e) {
      await _syncMediaState(
        phase: 'idle',
        error: FriendlyErrorFormatter.format(
          e,
          action: 'join the call',
          nothingChanged: false,
        ).summary,
      );
    }
  }

  Future<void> _connectTalkWebSocket(
    String wsPath, {
    required String engineLabel,
  }) async {
    final uri = client.resolveWsUri(wsPath);
    if (_selectedSpeaker != null) {
      await _liveKit.selectAudioOutput(_selectedSpeaker);
    }
    final socket = await _connectTalk(uri, client.wsAuthHeaders());
    _socket = socket;
    await _out.start(_replySampleRate);

    _eventsSub = socket.events.listen(
      _onTalkEvent,
      onError: (Object err) => unawaited(
        _syncMediaState(
          phase: 'idle',
          error: FriendlyErrorFormatter.format(
            err,
            action: 'keep the voice call connected',
            nothingChanged: false,
          ).summary,
        ),
      ),
      onDone: () => unawaited(_syncMediaState(phase: 'idle')),
    );
    _audioSub = socket.audio.listen((Uint8List pcm) {
      _out.push(pcm);
    });

    final micFrames = await _mic.start(deviceLabel: _selectedMic);
    _micSub = micFrames.listen((Uint8List pcm) {
      if (!_micMuted) {
        _socket?.sendAudio(pcm);
      }
    });

    await _syncMediaState(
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
    final join = await client.postJson('/ai/calls/join', {
      'roomId': roomId,
      'conversationId': conversationId,
      'includeIno': true,
    });
    final serverUrl = (join['serverUrl'] ?? '').toString().trim();
    final token = (join['token'] ?? '').toString().trim();
    if (serverUrl.isEmpty || token.isEmpty || !serverUrl.startsWith('ws')) {
      await _syncMediaState(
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
      onParticipants: (names) => unawaited(
        _syncMediaState(
          phase: 'live',
          engine: 'LiveKit E2EE',
          participants: names,
        ),
      ),
      onTranscript: (speaker, text) =>
          unawaited(_appendTranscript(speaker, text)),
      onAgentPhase: (phase) =>
          unawaited(_syncMediaState(phase: 'live', agentPhase: phase)),
      onError: (msg) => unawaited(_syncMediaState(phase: 'live', error: msg)),
    );
    await _syncMediaState(
      phase: 'live',
      agentPhase: 'listening',
      engine: 'LiveKit E2EE',
    );
  }

  void _onTalkEvent(TalkSocketEvent event) {
    switch (event) {
      case TalkStateSocketEvent(:final state):
        if (state == 'listening') {
          _flushReplyBuffer();
        }
        unawaited(_syncMediaState(phase: 'live', agentPhase: state));
      case TalkHeardSocketEvent(:final text):
        unawaited(_appendTranscript('You', text));
      case TalkReplySocketEvent(:final delta):
        _replyBuffer.write(delta);
        if (delta.contains('.') ||
            delta.contains('!') ||
            delta.contains('?') ||
            delta.contains('\n') ||
            _replyBuffer.length >= 160) {
          _flushReplyBuffer();
        } else {
          _replyFlushTimer?.cancel();
          _replyFlushTimer = Timer(
            const Duration(milliseconds: 650),
            _flushReplyBuffer,
          );
        }
      case TalkCancelSocketEvent():
        _out.flush();
        _replyFlushTimer?.cancel();
        _replyFlushTimer = null;
        _replyBuffer.clear();
        unawaited(_syncMediaState(phase: 'live', agentPhase: 'listening'));
      case TalkErrorSocketEvent(
        :final message,
        :final code,
        :final fallback,
        :final utilizationRatio,
        :final resetAt,
        :final periodKey,
      ):
        unawaited(
          _syncMediaState(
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

  void _flushReplyBuffer() {
    _replyFlushTimer?.cancel();
    _replyFlushTimer = null;
    if (_replyBuffer.isEmpty) return;
    final full = _replyBuffer.toString().trim();
    _replyBuffer.clear();
    if (full.isNotEmpty) {
      unawaited(_appendTranscript('Ino', full));
    }
  }

  void interruptAssistant() {
    _out.flush();
    _socket?.sendControl('barge_in');
    if (_liveKit.isConnected) {
      unawaited(_liveKit.sendInterrupt());
    }
  }

  Future<void> endCall() async {
    final room = _activeRoomId;
    await _teardownActiveSession();
    if (room != null && room.isNotEmpty && room != 'assistant') {
      try {
        await client.postJson('/ai/calls/leave', {'roomId': room});
      } catch (_) {}
    }
    await _syncMediaState(phase: 'idle', agentPhase: 'listening', engine: '');
  }

  Future<void> _toggleChatDictation() async {
    if (!_dictating) {
      _dictating = true;
      _dictationPcm.clear();
      try {
        final stream = await _mic.start(deviceLabel: _selectedMic);
        _dictationSub = stream.listen((chunk) {
          if (_dictationPcm.length + chunk.length <= _maxDictationPcmBytes) {
            _dictationPcm.add(chunk);
          }
        });
      } catch (_) {
        _dictating = false;
      }
      return;
    }

    _dictating = false;
    await _mic.stop();
    await _dictationSub?.cancel();
    _dictationSub = null;
    final pcm = _dictationPcm.takeBytes();
    if (pcm.length < 320) return;
    final wav = _wrapWav(pcm, 16000);
    try {
      final res = await client.postAudioWav(
        '/ai/transcribe',
        wav,
        timeout: const Duration(seconds: 25),
      );
      final text = (res['text'] ?? '').toString().trim();
      if (text.isNotEmpty) {
        await client.dispatchScreenAct(
          appId: 'ino',
          target: '.',
          signal: 'chat.screen.append-draft',
          value: text,
        );
      }
    } catch (_) {
      // Surface failure cleanly without crashing the desktop shell.
    }
  }

  Future<void> _appendTranscript(String speaker, String text) async {
    try {
      await client.dispatchScreenAct(
        appId: 'calls',
        target: '.',
        signal: 'calls.screen.append-utterance',
        value: '$speaker|$text',
      );
    } catch (_) {}
  }

  Future<void> _syncMediaState({
    String? phase,
    String? agentPhase,
    String? engine,
    String? error,
    List<String>? participants,
    String? quotaCode,
    String? fallback,
    double? utilizationRatio,
    String? resetAt,
    String? periodKey,
  }) async {
    try {
      await client.dispatchScreenAct(
        appId: 'calls',
        target: '.',
        signal: 'calls.screen.sync-media',
        value: jsonEncode({
          'phase': ?phase,
          'agentPhase': ?agentPhase,
          'engine': ?engine,
          'error': ?error,
          'participants': ?participants,
          'quotaCode': ?quotaCode,
          'fallback': ?fallback,
          'utilizationRatio': ?utilizationRatio,
          'resetAt': ?resetAt,
          'periodKey': ?periodKey,
        }),
      );
    } catch (_) {}
  }

  Future<void> _teardownActiveSession() async {
    _activeRoomId = null;
    _flushReplyBuffer();
    await _mic.stop();
    await _micSub?.cancel();
    _micSub = null;
    await _out.stop();
    await _audioSub?.cancel();
    _audioSub = null;
    await _eventsSub?.cancel();
    _eventsSub = null;
    final socket = _socket;
    _socket = null;
    if (socket != null) {
      await socket.close();
    }
    await _liveKit.disconnect();
  }

  Future<void> dispose() async {
    await _dictationSub?.cancel();
    await _teardownActiveSession();
  }

  static Uint8List _wrapWav(Uint8List pcm16, int sampleRate) {
    final byteRate = sampleRate * 2;
    final dataSize = pcm16.length;
    final out = Uint8List(44 + dataSize);
    final bd = ByteData.sublistView(out);
    out.setRange(0, 4, ascii.encode('RIFF'));
    bd.setUint32(4, 36 + dataSize, Endian.little);
    out.setRange(8, 12, ascii.encode('WAVE'));
    out.setRange(12, 16, ascii.encode('fmt '));
    bd.setUint32(16, 16, Endian.little);
    bd.setUint16(20, 1, Endian.little);
    bd.setUint16(22, 1, Endian.little);
    bd.setUint32(24, sampleRate, Endian.little);
    bd.setUint32(28, byteRate, Endian.little);
    bd.setUint16(32, 2, Endian.little);
    bd.setUint16(34, 16, Endian.little);
    out.setRange(36, 40, ascii.encode('data'));
    bd.setUint32(40, dataSize, Endian.little);
    out.setRange(44, 44 + dataSize, pcm16);
    return out;
  }
}
