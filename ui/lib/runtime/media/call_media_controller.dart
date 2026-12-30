import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter/foundation.dart' show ValueListenable;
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
  }) : _mic = mic ?? RecordMicStream(),
       _out = audioOut ?? AudioPlayersAudioOut(),
       _liveKit = liveKit ?? LiveKitCallBridge(),
       _connectTalk =
           connectTalk ??
           ((uri, headers) => WsTalkSocket.connect(uri, headers: headers));

  static const int _replySampleRate = 24000;
  static const int _maxDictationPcmBytes = 5 * 1024 * 1024;

  final KernelClient client;
  final MicStream _mic;
  final AudioOut _out;
  final LiveKitCallBridge _liveKit;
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
  String? _selectedMic;
  String? _selectedSpeaker;
  String? _activeRoomId;
  final StringBuffer _replyBuffer = StringBuffer();

  ValueListenable<List<CallVideoTrackInfo>> get videoTracks =>
      _liveKit.videoTracks;

  Future<void> syncDevicesToCallsScreen() async {
    try {
      final mics = await _mic.listInputDevices();
      final speakers = await _liveKit.enumerateAudioOutputs();
      await client.dispatchScreenAct(
        appId: 'calls',
        target: '.',
        signal: 'calls.screen.sync-devices',
        value: jsonEncode({'mics': mics, 'speakers': speakers}),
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
        await selectMicrophone(cmd.value);
      case 'calls.screen.select-speaker':
        await selectSpeaker(cmd.value);
      case 'calls.screen.toggle-device-picker':
        unawaited(syncDevicesToCallsScreen());
      case 'calls.screen.barge-in':
        interruptAssistant();
    }
  }

  Future<void> selectMicrophone(String? deviceLabel) async {
    final target = deviceLabel?.trim();
    if (target == null || target.isEmpty) return;
    final previous = _selectedMic;

    if (_liveKit.isConnected) {
      try {
        await _liveKit.setAudioInputDevice(target);
        _selectedMic = target;
        await _syncMediaState(phase: 'live', error: '');
      } catch (e) {
        _selectedMic = previous;
        await _syncMediaState(
          phase: 'live',
          error: _formatDeviceError('switch the microphone', target, e),
        );
      }
      return;
    }

    if (_socket != null) {
      await _micSub?.cancel();
      _micSub = null;
      await _mic.stop();
      try {
        final nextFrames = await _mic.start(deviceLabel: target);
        _attachMicStream(nextFrames);
        _selectedMic = target;
        await _syncMediaState(phase: 'live', error: '');
      } catch (e) {
        _selectedMic = previous;
        try {
          final fallbackFrames = await _mic.start(deviceLabel: previous);
          _attachMicStream(fallbackFrames);
        } catch (_) {}
        await _syncMediaState(
          phase: 'live',
          error: _formatDeviceError('switch the microphone', target, e),
        );
      }
      return;
    }

    _selectedMic = target;
  }

  Future<void> selectSpeaker(String? deviceLabel) async {
    final target = deviceLabel?.trim();
    if (target == null || target.isEmpty) return;
    final previous = _selectedSpeaker;

    if (_liveKit.isConnected) {
      try {
        await _liveKit.setAudioOutputDevice(target);
        _selectedSpeaker = target;
        await _syncMediaState(phase: 'live', error: '');
      } catch (e) {
        _selectedSpeaker = previous;
        await _syncMediaState(
          phase: 'live',
          error: _formatDeviceError('switch the speaker', target, e),
        );
      }
      return;
    }

    if (_socket != null) {
      try {
        await _out.setOutputDevice(target);
        _selectedSpeaker = target;
        await _syncMediaState(phase: 'live', error: '');
      } catch (e) {
        _selectedSpeaker = previous;
        await _syncMediaState(
          phase: 'live',
          error: _formatDeviceError('switch the speaker', target, e),
        );
      }
      return;
    }

    _selectedSpeaker = target;
    try {
      await _out.setOutputDevice(target);
    } catch (_) {}
  }

  void _attachMicStream(Stream<Uint8List> micFrames) {
    _micSub = micFrames.listen((Uint8List pcm) {
      if (!_micMuted) {
        _socket?.sendAudio(pcm);
      }
    });
  }

  static String _formatDeviceError(String action, String device, Object err) {
    final detail = err is StateError ? err.message : err.toString();
    if (detail.trim().isNotEmpty && detail.length <= 160) {
      return 'Couldn\'t $action to "$device". Your call is still active on the previous device. ($detail)';
    }
    return 'Couldn\'t $action to "$device". Your call is still active on the previous device.';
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
    final socket = await _connectTalk(uri, client.wsAuthHeaders());
    _socket = socket;
    await _out.start(_replySampleRate);
    if (_selectedSpeaker != null && _selectedSpeaker!.isNotEmpty) {
      try {
        await _out.setOutputDevice(_selectedSpeaker);
      } catch (_) {}
    }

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
    _attachMicStream(micFrames);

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
    if (_selectedMic != null && _selectedMic!.isNotEmpty) {
      try {
        await _liveKit.setAudioInputDevice(_selectedMic!);
      } catch (_) {}
    }
    if (_selectedSpeaker != null && _selectedSpeaker!.isNotEmpty) {
      try {
        await _liveKit.setAudioOutputDevice(_selectedSpeaker!);
      } catch (_) {}
    }
    await _syncMediaState(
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
            unawaited(_appendTranscript('Assistant', full));
          }
        }
        unawaited(_syncMediaState(phase: 'live', agentPhase: state));
      case TalkHeardSocketEvent(:final text):
        unawaited(_appendTranscript('You', text));
      case TalkReplySocketEvent(:final delta):
        _replyBuffer.write(delta);
      case TalkCancelSocketEvent():
        _out.flush();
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
    await _dictationSub?.cancel();
    _dictationSub = null;
    await _mic.stop();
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
          signal: 'chat.screen.send',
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
    if (socket != null) {
      await socket.close();
    }
    await _liveKit.disconnect();
  }

  Future<void> dispose() async {
    await _dictationSub?.cancel();
    await _teardownActiveSession();
    await _liveKit.dispose();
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
