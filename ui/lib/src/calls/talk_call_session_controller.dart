import 'dart:async';
import 'dart:math' as math;

import 'package:flutter/foundation.dart';
import 'package:livekit_client/livekit_client.dart';

import '../widgets/voice/audio_out.dart';
import '../widgets/voice/mic_stream.dart';
import '../widgets/voice/talk_socket.dart';
import 'call_session_controller.dart';

/// Thin [CallSessionController] adapter over the legacy `/ai/talk` WebSocket
/// pipeline (`TalkSocket` + `RecordMicStream` + `SoLoudAudioOut`), used strictly
/// as an offline/local-desktop fallback when `POST /ai/calls/start` returns
/// `websocket_talk`.
class TalkCallSessionController extends ChangeNotifier
    implements CallSessionController {
  TalkCallSessionController({
    required this.conversationId,
    required this.callTitle,
    required this.connectSocket,
    required this.mic,
    required this.out,
  });

  static const int _replySampleRate = 24000;
  static const int _maxCaptions = 50;
  static const int _maxTools = 12;

  @override
  final String conversationId;

  @override
  final String callTitle;

  final Future<TalkSocket> Function() connectSocket;
  final MicStream mic;
  final AudioOut out;

  TalkSocket? _socket;
  StreamSubscription<TalkEvent>? _eventsSub;
  StreamSubscription<Uint8List>? _audioSub;
  StreamSubscription<Uint8List>? _micSub;

  DateTime? _connectedAt;
  bool _connecting = false;
  bool _connected = false;
  bool _disposed = false;
  bool _tornDown = false;
  bool _micEnabled = true;
  bool _speakerMuted = false;
  bool _cameraEnabled = false;
  bool _screenSharing = false;
  String? _screenShareSourceName;
  double _localAudioLevel = 0.0;
  double _remoteAudioLevel = 0.0;
  TalkPhase _phase = TalkPhase.listening;
  String? _error;
  String _replyBuffer = '';
  int _turnSeq = 0;
  String? _activeReplyTurnId;
  int _turnEpoch = 0;
  int _interruptedEpoch = -1;

  /// Current monotonic speaking turn epoch.
  int get turnEpoch => _turnEpoch;

  /// True while incoming PCM frames are gated after an interrupt until a newer
  /// speaking turn (`_turnEpoch > _interruptedEpoch`) begins.
  bool get isAudioGated =>
      _interruptedEpoch >= 0 && _turnEpoch <= _interruptedEpoch;

  final List<CallCaptionEntry> _captions = <CallCaptionEntry>[];
  final List<CallToolActivity> _activeTools = <CallToolActivity>[];

  @override
  String? get roomId => null;

  @override
  bool get isDisposed => _disposed;

  @override
  bool get isConnected => _connected;

  @override
  bool get isConnecting => _connecting;

  @override
  bool get isReconnecting => false;

  @override
  DateTime? get connectedAt => _connectedAt;

  @override
  Duration get elapsed => _connectedAt == null
      ? Duration.zero
      : DateTime.now().difference(_connectedAt!);

  @override
  bool get isMicEnabled => _micEnabled;

  @override
  bool get isSpeakerMuted => _speakerMuted;

  @override
  bool get isCameraEnabled => _cameraEnabled;

  bool get isScreenSharing => _screenSharing;

  String? get screenShareSourceName => _screenShareSourceName;

  @override
  bool get canPlaybackAudio => true;

  @override
  double get localAudioLevel => _localAudioLevel;

  @override
  double get remoteAudioLevel => _remoteAudioLevel;

  @override
  bool get includeIno => true;

  @override
  bool get agentDispatched => _connected;

  @override
  String? get agentDispatchError => null;

  @override
  bool get isInoConnected => _connected;

  @override
  String? get inoState => _connected ? _phase.name : null;

  @override
  CallAgentPhase get inoPhase {
    if (_error != null) return CallAgentPhase.failed;
    if (_connecting) return CallAgentPhase.connecting;
    if (!_connected) return CallAgentPhase.waiting;
    return switch (_phase) {
      TalkPhase.listening => CallAgentPhase.listening,
      TalkPhase.thinking => CallAgentPhase.thinking,
      TalkPhase.speaking => CallAgentPhase.speaking,
    };
  }

  @override
  bool get pushToAskActive => false;

  @override
  bool get canSummonIno => false;

  @override
  String? get error => _error;

  @override
  String? get inoError => null;

  @override
  List<CallCaptionEntry> get captions => List.unmodifiable(_captions);

  @override
  List<CallToolActivity> get activeTools => List.unmodifiable(_activeTools);

  @override
  CallDeviceCapabilities get capabilities => const CallDeviceCapabilities(
    canSelectMic: true,
    canSelectSpeaker: true,
    canSelectCamera: true,
    canToggleVideo: true,
    canInvite: false,
    canPushToAsk: false,
    canInterrupt: true,
  );

  @override
  int get localTrackPublishRevision => 0;

  @override
  Room? get liveKitRoom => null;

  @override
  LocalParticipant? get localParticipant => null;

  @override
  List<RemoteParticipant> get remoteParticipants => const [];

  @override
  List<Participant> get allParticipants => const [];

  @override
  bool get hasAnyActiveVideo => false;

  @override
  CallSurfaceMode get preferredSurfaceMode => CallSurfaceMode.audioStage;

  void _safeNotify() {
    if (!_disposed) {
      notifyListeners();
    }
  }

  /// Opens the `/ai/talk` WebSocket, audio sink, and microphone stream.
  Future<void> connect() async {
    if (_disposed || _connecting || _connected) return;
    _connecting = true;
    _error = null;
    _safeNotify();

    try {
      await out.start(_replySampleRate);
      if (_disposed || _tornDown) {
        await out.stop();
        return;
      }

      final socket = await connectSocket();
      if (_disposed || _tornDown) {
        await socket.close();
        await out.stop();
        return;
      }

      _socket = socket;
      _eventsSub = socket.events.listen(_onEvent, onError: _onError);
      _audioSub = socket.audio.listen(_onAudio, onError: _onError);

      final micStream = await mic.start();
      if (_disposed || _tornDown) {
        await mic.stop();
        await _teardown();
        return;
      }

      _micSub = micStream.listen(_onMicFrame, onError: _onError);
      _connected = true;
      _connectedAt = DateTime.now();
    } catch (e) {
      _error = '$e';
      await _teardown();
    } finally {
      _connecting = false;
      _safeNotify();
    }
  }

  void _onMicFrame(Uint8List pcm16) {
    if (_disposed || _tornDown) return;
    if (_micEnabled) {
      _socket?.send(pcm16);
    }
    final rms = _micEnabled ? _pcm16Rms(pcm16) : 0.0;
    final smoothed = (_localAudioLevel * 0.55 + rms * 0.45).clamp(0.0, 1.0);
    if ((smoothed - _localAudioLevel).abs() > 0.02) {
      _localAudioLevel = smoothed;
      _safeNotify();
    }
  }

  void _onAudio(Uint8List pcm16) {
    if (_disposed || _tornDown) return;
    if (isAudioGated) return;
    if (!_speakerMuted) {
      out.push(pcm16);
    }
    final rms = _speakerMuted ? 0.0 : _pcm16Rms(pcm16);
    final smoothed = (_remoteAudioLevel * 0.55 + rms * 0.45).clamp(0.0, 1.0);
    if ((smoothed - _remoteAudioLevel).abs() > 0.02) {
      _remoteAudioLevel = smoothed;
      _safeNotify();
    }
  }

  void _onEvent(TalkEvent event) {
    if (_disposed || _tornDown) return;
    switch (event) {
      case TalkStateEvent(:final state):
        if (state == TalkPhase.speaking) {
          _turnEpoch++;
        }
        _phase = state;
        if (state != TalkPhase.speaking) {
          _remoteAudioLevel = 0.0;
        }
        if (state == TalkPhase.listening) {
          _finalizeActiveReplyCaption(interrupted: false);
        }
        _safeNotify();
      case TalkHeardEvent(:final text):
        final trimmed = text.trim();
        _finalizeActiveReplyCaption(interrupted: false);
        _replyBuffer = '';
        _activeReplyTurnId = null;
        _activeTools.clear();
        if (trimmed.isNotEmpty) {
          _upsertCaption(
            CallCaptionEntry(
              turnId: 'talk-you-${++_turnSeq}',
              speaker: 'You',
              text: trimmed,
              isFinal: true,
            ),
          );
        }
        _safeNotify();
      case TalkReplyEvent(:final text):
        _replyBuffer = '$_replyBuffer$text';
        final trimmed = _replyBuffer.trim();
        if (trimmed.isNotEmpty) {
          _activeReplyTurnId ??= 'talk-ino-${++_turnSeq}';
          _upsertCaption(
            CallCaptionEntry(
              turnId: _activeReplyTurnId!,
              speaker: callTitle,
              text: trimmed,
              isFinal: false,
            ),
          );
          _safeNotify();
        }
      case TalkToolEvent():
        _upsertTool(
          CallToolActivity(
            callId: event.callId.isNotEmpty ? event.callId : event.name,
            name: event.name,
            status: event.status.name,
            label: event.displayLabel,
          ),
        );
        _safeNotify();
      case TalkCancelEvent():
        _interruptedEpoch = _turnEpoch;
        out.flush();
        _phase = TalkPhase.listening;
        _remoteAudioLevel = 0.0;
        _finalizeActiveReplyCaption(interrupted: true);
        _activeTools.removeWhere((t) => t.status == 'running');
        _safeNotify();
      case TalkErrorEvent(:final message):
        out.flush();
        final lower = message.toLowerCase();
        if (lower.contains('stopped by caller') ||
            lower.contains('cancelled by caller') ||
            lower.contains('canceled by caller')) {
          _remoteAudioLevel = 0.0;
          _safeNotify();
          return;
        }
        _error = message;
        _remoteAudioLevel = 0.0;
        _safeNotify();
    }
  }

  void _onError(Object error) {
    if (_disposed || _tornDown) return;
    final msg = '$error';
    if (msg.toLowerCase().contains('stopped by caller')) {
      return;
    }
    out.flush();
    _error = msg;
    _safeNotify();
  }

  void _upsertCaption(CallCaptionEntry entry) {
    final idx = _captions.indexWhere((c) => c.turnId == entry.turnId);
    if (idx >= 0) {
      _captions[idx] = entry;
    } else {
      _captions.add(entry);
      if (_captions.length > _maxCaptions) {
        _captions.removeAt(0);
      }
    }
  }

  void _upsertTool(CallToolActivity activity) {
    final idx = _activeTools.indexWhere((t) => t.callId == activity.callId);
    if (idx >= 0) {
      _activeTools[idx] = activity;
    } else {
      _activeTools.add(activity);
      if (_activeTools.length > _maxTools) {
        _activeTools.removeAt(0);
      }
    }
  }

  static double _pcm16Rms(Uint8List bytes) {
    final samples = bytes.length ~/ 2;
    if (samples == 0) return 0.0;
    final view = ByteData.sublistView(bytes);
    var sumSquares = 0.0;
    for (var i = 0; i < samples; i++) {
      final sample = view.getInt16(i * 2, Endian.little) / 32768.0;
      sumSquares += sample * sample;
    }
    return math.sqrt(sumSquares / samples).clamp(0.0, 1.0);
  }

  @override
  Future<void> toggleMic() async {
    if (_disposed) return;
    _micEnabled = !_micEnabled;
    if (!_micEnabled) {
      _localAudioLevel = 0.0;
    }
    _safeNotify();
  }

  @override
  Future<void> toggleSpeakerMute() async {
    if (_disposed) return;
    _speakerMuted = !_speakerMuted;
    if (_speakerMuted) {
      out.flush();
      _remoteAudioLevel = 0.0;
    }
    _safeNotify();
  }

  @override
  Future<void> toggleCamera() async {
    if (_disposed) return;
    _cameraEnabled = !_cameraEnabled;
    _safeNotify();
  }

  Future<void> toggleScreenShare({String? sourceName}) async {
    if (_disposed) return;
    if (_screenSharing &&
        (sourceName == null || sourceName == _screenShareSourceName)) {
      _screenSharing = false;
      _screenShareSourceName = null;
    } else {
      _screenSharing = true;
      _screenShareSourceName = sourceName ?? 'Entire Screen';
    }
    _safeNotify();
  }

  Future<void> reconnect() async {
    if (_disposed) return;
    await _teardown();
    _tornDown = false;
    _error = null;
    await connect();
  }

  @override
  Future<void> enableAudioPlayback() async {}

  @override
  Future<void> sendPushToAsk({bool active = true}) async {}

  @override
  Future<void> summonIno() async {}

  void _finalizeActiveReplyCaption({required bool interrupted}) {
    final turnId = _activeReplyTurnId;
    if (turnId == null) return;
    final idx = _captions.indexWhere((c) => c.turnId == turnId);
    if (idx >= 0) {
      final existing = _captions[idx];
      if (!existing.isFinal) {
        final nextText = interrupted && !existing.text.endsWith('—')
            ? '${existing.text}—'
            : existing.text;
        _captions[idx] = CallCaptionEntry(
          turnId: existing.turnId,
          speaker: existing.speaker,
          text: nextText,
          isFinal: true,
        );
      }
    }
    _replyBuffer = '';
    _activeReplyTurnId = null;
  }

  @override
  Future<void> sendInterrupt() async {
    if (_disposed) return;
    _interruptedEpoch = _turnEpoch;
    _socket?.interrupt();
    out.flush();
    _phase = TalkPhase.listening;
    _remoteAudioLevel = 0.0;
    _finalizeActiveReplyCaption(interrupted: true);
    _activeTools.removeWhere((t) => t.status == 'running');
    _safeNotify();
  }

  Future<void> _teardown() async {
    if (_tornDown) return;
    _tornDown = true;
    _connected = false;
    _connectedAt = null;
    _localAudioLevel = 0.0;
    _remoteAudioLevel = 0.0;
    _turnEpoch = 0;
    _interruptedEpoch = -1;

    final micSub = _micSub;
    final eventsSub = _eventsSub;
    final audioSub = _audioSub;
    final socket = _socket;
    _micSub = null;
    _eventsSub = null;
    _audioSub = null;
    _socket = null;

    const teardownTimeout = Duration(milliseconds: 250);
    await Future.wait(<Future<void>>[
      if (micSub != null)
        micSub.cancel().timeout(teardownTimeout).catchError((Object _) {}),
      if (eventsSub != null)
        eventsSub.cancel().timeout(teardownTimeout).catchError((Object _) {}),
      if (audioSub != null)
        audioSub.cancel().timeout(teardownTimeout).catchError((Object _) {}),
      Future<void>.sync(mic.stop)
          .timeout(teardownTimeout)
          .catchError((Object _) {}),
      if (socket != null)
        socket.close().timeout(teardownTimeout).catchError((Object _) {}),
      Future<void>.sync(out.stop)
          .timeout(teardownTimeout)
          .catchError((Object _) {}),
    ]);
  }

  @override
  void clearError() {
    if (_error == null) return;
    _error = null;
    notifyListeners();
  }

  @override
  Future<void> disconnect() async {
    await _teardown();
    _safeNotify();
  }

  @override
  void dispose() {
    if (_disposed) return;
    _disposed = true;
    unawaited(_teardown());
    super.dispose();
  }
}
