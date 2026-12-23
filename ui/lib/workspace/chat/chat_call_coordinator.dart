import 'package:flutter/widgets.dart';

import '../../src/calls/calls.dart';
import '../../src/composition/brain_session_controller.dart';
import '../../src/core/friendly_error_formatter.dart';
import '../../src/core/ui_client.dart';
import '../../src/media/audio_out.dart';
import '../../src/media/mic_stream.dart';
import '../../src/media/talk_socket.dart';
import 'chat_workspace_client.dart';

class ChatCallCoordinator extends ChangeNotifier {
  ChatCallCoordinator({
    this.session,
    CallGateway? callGateway,
    this.talkConnector,
    this.createMicStream,
    this.createAudioOut,
  }) : _explicitGateway = callGateway;

  final BrainSessionController? session;
  final CallGateway? _explicitGateway;
  final Future<TalkSocket> Function(String conversationId)? talkConnector;
  final MicStream Function()? createMicStream;
  final AudioOut Function()? createAudioOut;

  bool _starting = false;
  FriendlyError? _callError;
  String? _activeCallThreadId;
  VoidCallback? _closeActiveCall;
  bool _disposed = false;

  bool get starting => _starting;
  FriendlyError? get callError => _callError;
  String? get activeCallThreadId => _activeCallThreadId;

  CallGateway? get _resolvedGateway {
    if (_explicitGateway != null) return _explicitGateway;
    final uiClient = session?.client;
    return uiClient == null ? null : CallGateway(uiClient);
  }

  void dismissError() {
    if (_callError == null) return;
    _callError = null;
    _notify();
  }

  void closeActiveCall() {
    final close = _closeActiveCall;
    _closeActiveCall = null;
    _activeCallThreadId = null;
    close?.call();
    _notify();
  }

  Future<void> startCall(
    BuildContext context, {
    required ChatShelfThreadDto thread,
    required bool video,
  }) async {
    if (_starting || _disposed) return;
    _starting = true;
    _callError = null;
    _notify();

    final threadId = thread.threadId;
    final resolvedTalk = talkConnector ?? session?.client?.talk;
    final displayName =
        session?.profileDisplayName ??
        session?.client?.displayName ??
        session?.client?.principalId;
    final callHostBrain = thread.activeCallHostBrainId ?? thread.hostBrainId;

    try {
      final result = await executeCallLaunch(
        context: context,
        gateway: _resolvedGateway,
        conversationId: threadId,
        callTitle: thread.title,
        videoEnabled: video,
        includeIno: true,
        mode: video ? 'video' : 'audio',
        hostBrain: callHostBrain,
        conversationHost: thread.hostBrainId,
        roomId: thread.activeCallRoomId,
        displayName: displayName,
        talkConnector: resolvedTalk,
        createMicStream: createMicStream,
        createAudioOut: createAudioOut,
        onClosed: () {
          if (_activeCallThreadId == threadId) {
            _activeCallThreadId = null;
            _closeActiveCall = null;
            _notify();
          }
        },
      );
      if (_disposed) return;
      if (result.closeHandle != null) {
        _activeCallThreadId = threadId;
        _closeActiveCall = result.closeHandle;
      }
      _callError = result.error;
    } finally {
      if (!_disposed) {
        _starting = false;
        _notify();
      }
    }
  }

  void _notify() {
    if (!_disposed) notifyListeners();
  }

  @override
  void dispose() {
    _disposed = true;
    super.dispose();
  }
}
