import 'dart:async';
import 'dart:math' as math;

import 'package:flutter/foundation.dart';
import 'package:livekit_client/livekit_client.dart';

import '../widgets/voice/audio_out.dart';
import '../widgets/voice/mic_stream.dart';
import '../widgets/voice/talk_socket.dart';
import 'call_session_controller.dart';
part 'talk_call_session_controller_events.dart';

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

  int get turnEpoch => _turnEpoch;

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
