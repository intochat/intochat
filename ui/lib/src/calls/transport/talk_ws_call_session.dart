import 'dart:async';

import 'package:flutter/foundation.dart';

import '../../media/audio_out.dart';
import '../../media/mic_stream.dart';
import '../../media/talk_socket.dart';
import '../domain/call_session.dart';
import '../domain/call_state.dart';

final class TalkWsCallSession implements CallSession {
  TalkWsCallSession({
    required this.conversationId,
    required this.callTitle,
    required this.connectSocket,
    required this.mic,
    required this.out,
  }) : _state = ValueNotifier(
         CallState(
           callTitle: callTitle,
           conversationId: conversationId,
           includeIno: true,
           canToggleVideo: false,
           canScreenShare: false,
           canInterrupt: true,
         ),
       );

  static const int _replySampleRate = 24000;
  static const int _maxCaptions = 50;

  final String conversationId;
  final String callTitle;
  final Future<TalkSocket> Function() connectSocket;
  final MicStream mic;
  final AudioOut out;

  final ValueNotifier<CallState> _state;
  TalkSocket? _socket;
  StreamSubscription<TalkEvent>? _eventsSub;
  StreamSubscription<Uint8List>? _audioSub;
  StreamSubscription<Uint8List>? _micSub;
  final List<CallCaption> _captions = [];
  final List<CallToolActivity> _tools = [];
  bool _disposed = false;
  int _turnSeq = 0;
  String? _activeReplyId;
  String _replyBuffer = '';

  @override
  ValueListenable<CallState> get state => _state;

  @override
  bool get isDisposed => _disposed;

  Future<void> connect() async {
    if (_disposed) return;
    _emit(_state.value.copyWith(phase: CallPhase.connecting, clearError: true));
    try {
      final socket = await connectSocket();
      if (_disposed) {
        await socket.close();
        return;
      }
      _socket = socket;
      await out.start(_replySampleRate);
      _eventsSub = socket.events.listen(
        _onEvent,
        onError: _onError,
        onDone: _onDone,
      );
      _audioSub = socket.audio.listen((Uint8List pcm) {
        if (!_state.value.speakerMuted && !_disposed) {
          out.push(pcm);
        }
      });
      final micFrames = await mic.start();
      _micSub = micFrames.listen((Uint8List pcm) {
        if (_state.value.micEnabled && !_disposed) {
          _socket?.send(pcm);
        }
      });
      _emit(
        _state.value.copyWith(
          phase: CallPhase.connected,
          connectedAt: DateTime.now(),
          agentPhase: CallAgentPhase.listening,
        ),
      );
    } catch (e) {
      if (!_disposed) {
        _emit(_state.value.copyWith(phase: CallPhase.failed, error: '$e'));
      }
    }
  }

  void _onEvent(TalkEvent event) {
    if (_disposed) return;
    switch (event) {
      case TalkStateEvent(:final state):
        final phase = switch (state) {
          TalkPhase.listening => CallAgentPhase.listening,
          TalkPhase.thinking => CallAgentPhase.thinking,
          TalkPhase.speaking => CallAgentPhase.speaking,
        };
        if (state == TalkPhase.listening) {
          _activeReplyId = null;
          _replyBuffer = '';
        }
        _emit(_state.value.copyWith(agentPhase: phase));
      case TalkHeardEvent(:final text):
        if (text.trim().isEmpty) return;
        _pushCaption(
          CallCaption(
            turnId: 'user-${++_turnSeq}',
            speaker: 'You',
            text: text.trim(),
            isFinal: true,
          ),
        );
      case TalkReplyEvent(:final text):
        _activeReplyId ??= 'ino-${++_turnSeq}';
        _replyBuffer += text;
        _pushCaption(
          CallCaption(
            turnId: _activeReplyId!,
            speaker: 'Ino',
            text: _replyBuffer.trim(),
            isFinal: false,
          ),
        );
      case TalkToolEvent(
        :final callId,
        :final name,
        :final status,
        :final displayLabel,
      ):
        final tool = CallToolActivity(
          callId: callId,
          name: name,
          status: status.name,
          label: displayLabel,
        );
        final idx = _tools.indexWhere((t) => t.callId == callId);
        if (idx >= 0) {
          _tools[idx] = tool;
        } else {
          _tools.add(tool);
        }
        _emit(_state.value.copyWith(activeTools: List.unmodifiable(_tools)));
      case TalkCancelEvent():
        out.flush();
        _activeReplyId = null;
        _replyBuffer = '';
      case TalkErrorEvent(:final message):
        _emit(_state.value.copyWith(error: message));
    }
  }

  void _pushCaption(CallCaption entry) {
    final idx = _captions.indexWhere((c) => c.turnId == entry.turnId);
    if (idx >= 0) {
      _captions[idx] = entry;
    } else {
      _captions.add(entry);
      if (_captions.length > _maxCaptions) _captions.removeAt(0);
    }
    _emit(_state.value.copyWith(captions: List.unmodifiable(_captions)));
  }

  void _onError(Object err) => _emit(_state.value.copyWith(error: '$err'));

  void _onDone() => _emit(_state.value.copyWith(phase: CallPhase.ended));

  @override
  Future<void> toggleMic() async {
    _emit(_state.value.copyWith(micEnabled: !_state.value.micEnabled));
  }

  @override
  Future<void> toggleSpeakerMute() async {
    final next = !_state.value.speakerMuted;
    if (next) out.flush();
    _emit(_state.value.copyWith(speakerMuted: next));
  }

  @override
  Future<void> toggleCamera() async {}

  @override
  Future<void> toggleScreenShare({
    String? sourceId,
    bool captureAudio = true,
  }) async {}

  @override
  Future<void> interruptAssistant() async {
    out.flush();
    _socket?.interrupt();
  }

  @override
  Future<void> summonIno() async {}

  @override
  void clearError() => _emit(_state.value.copyWith(clearError: true));

  @override
  Future<void> disconnect() async {
    await _micSub?.cancel();
    await _eventsSub?.cancel();
    await _audioSub?.cancel();
    await mic.stop();
    await out.stop();
    await _socket?.close();
    _socket = null;
    _emit(_state.value.copyWith(phase: CallPhase.ended));
  }

  @override
  void dispose() {
    if (_disposed) return;
    _disposed = true;
    unawaited(disconnect());
    _state.dispose();
  }

  void _emit(CallState next) {
    if (!_disposed) _state.value = next;
  }
}
