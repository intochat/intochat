import 'package:flutter/material.dart';

import '../../src/calls/call_api.dart';
import '../../src/calls/call_overlay_shell.dart';
import '../../src/composition/brain_session_controller.dart';
import '../../src/core/friendly_error_formatter.dart';
import '../../src/core/ui_client.dart';
import '../../src/widgets/voice/audio_out.dart';
import '../../src/widgets/voice/mic_stream.dart';
import '../../src/widgets/voice/talk_socket.dart';
import 'chat_workspace_client.dart';

/// Unified call coordinator for [ChatWorkspaceWindow] (`DESIGN.md §13.5`).
class ChatCallCoordinator extends ChangeNotifier {
  ChatCallCoordinator({
    this.session,
    CallApi? callApi,
    this.talkConnector,
    this.createMicStream,
    this.createAudioOut,
  }) : _explicitCallApi = callApi;

  final BrainSessionController? session;
  final CallApi? _explicitCallApi;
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

  CallApi? get _resolvedCallApi {
    if (_explicitCallApi != null) return _explicitCallApi;
    final uiClient = session?.client;
    return uiClient == null ? null : CallApi.fromUiClient(uiClient);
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
    final localBrain = session?.brainId;
    // A call is hosted by the caller, not by the thread's host. For a friend-hosted DM the
    // remembered room id belongs to a room this brain may not host, so start the call locally
    // and let the server resolve the call host and room.
    final isRemoteHostedThread =
        thread.hostBrainId != null &&
        thread.hostBrainId!.isNotEmpty &&
        thread.hostBrainId != localBrain;

    try {
      final result = await executeCallLaunch(
        context: context,
        api: _resolvedCallApi,
        conversationId: threadId,
        callTitle: thread.title,
        videoEnabled: video,
        includeIno: thread.includeIno,
        mode: video ? 'video' : 'audio',
        hostBrain: thread.hostBrainId,
        conversationHost: thread.hostBrainId,
        roomId: isRemoteHostedThread ? null : thread.activeCallRoomId,
        displayName: displayName,
        talkConnector: resolvedTalk,
        createMicStream: createMicStream,
        createAudioOut: createAudioOut,
        errorWhenNoApi: true,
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
