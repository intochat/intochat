import 'dart:async';

import 'package:flutter/material.dart';

import '../../src/calls/call_api.dart';
import '../../src/calls/call_overlay_shell.dart';
import '../../src/calls/talk_call_session_controller.dart';
import '../../src/calls/web_audio_unlock.dart';
import '../../src/composition/brain_session_controller.dart';
import '../../src/core/friendly_error_formatter.dart';
import '../../src/core/ui_client.dart';
import '../../src/widgets/voice/audio_out.dart';
import '../../src/widgets/voice/mic_stream.dart';
import '../../src/widgets/voice/talk_socket.dart';
import 'chat_workspace_client.dart';

/// Unified call coordinator for [ChatWorkspaceWindow] (`DESIGN.md §13.5`).
///
/// Routes all voice & video call requests through `CallApi.startCall` into the
/// single root-overlay [CallStageView] (`showCallOverlay` with minimized
/// [MinimizedCallPill] PiP): LiveKit `peer_room` is primary for audio & video,
/// while `/ai/talk` is adapted via [TalkCallSessionController] strictly for
/// offline/local fallback.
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
    if (uiClient == null) return null;
    return CallApi.fromUiClient(uiClient);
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

    // Synchronously unlock Web AudioContext inside the user's button gesture
    // BEFORE awaiting HTTP calls (`POST /ai/calls/start`).
    primeWebAudioFromUserGesture();

    _starting = true;
    _callError = null;
    _notify();

    final actionLabel = video ? 'start the video call' : 'start the voice call';
    final includeIno = thread.includeIno;
    final api = _resolvedCallApi;

    try {
      if (api == null) {
        if (!video && _canStartTalk(thread.threadId)) {
          _openVoiceTalkOverlay(context, thread.threadId, thread.title);
          return;
        }
        _callError = FriendlyErrorFormatter.format(
          StateError('Calls are not connected for this session.'),
          action: actionLabel,
        );
        return;
      }

      final plan = await api.startCall(
        conversationId: thread.threadId,
        mode: video ? 'video' : 'audio',
        includeIno: includeIno,
        videoEnabled: video,
      );
      if (_disposed || !context.mounted) return;

      switch (plan.launchKind) {
        case CallLaunchKind.peerRoom:
          final threadId = thread.threadId;
          _activeCallThreadId = threadId;
          _closeActiveCall = showLiveKitCallOverlay(
            context: context,
            api: api,
            conversationId: threadId,
            callTitle: thread.title,
            includeIno: plan.includeIno,
            initialVideoEnabled: video || plan.videoEnabled,
            roomId: plan.roomId,
            onClosed: () {
              if (_activeCallThreadId == threadId) {
                _activeCallThreadId = null;
                _closeActiveCall = null;
                _notify();
              }
            },
          );
          return;

        case CallLaunchKind.websocketTalk:
        case CallLaunchKind.directWebRtc:
          // Offline/local `/ai/talk` fallback rendered inside the same unified
          // CallStageView overlay.
          if (!video && _canStartTalk(thread.threadId)) {
            _openVoiceTalkOverlay(context, thread.threadId, thread.title);
            return;
          }
          _callError = FriendlyError(
            summary: video
                ? 'Video calls need a live room connection. Try a voice call instead.'
                : 'Voice connection is unavailable right now.',
            technicalDetails: 'Launch plan: ${plan.kind}',
          );
          return;

        case CallLaunchKind.unavailable:
          _callError = FriendlyError(
            summary:
                (plan.unavailableReason != null &&
                    plan.unavailableReason!.trim().isNotEmpty)
                ? plan.unavailableReason!.trim()
                : 'Calls are currently unavailable for this chat.',
          );
          return;

        case CallLaunchKind.unknown:
          _callError = FriendlyError(
            summary: 'Could not $actionLabel. Try again in a moment.',
            technicalDetails: 'Unexpected launch plan: ${plan.kind}',
          );
          return;
      }
    } catch (e) {
      if (_disposed) return;
      _callError = FriendlyErrorFormatter.format(e, action: actionLabel);
    } finally {
      if (!_disposed) {
        _starting = false;
        _notify();
      }
    }
  }

  bool _canStartTalk(String threadId) {
    if (talkConnector != null) return true;
    final uiClient = session?.client;
    return uiClient != null;
  }

  void _openVoiceTalkOverlay(
    BuildContext context,
    String threadId,
    String title,
  ) {
    final connector =
        talkConnector ??
        (id) {
          final uiClient = session!.client!;
          return uiClient.talk(id);
        };
    final talkSession = TalkCallSessionController(
      conversationId: threadId,
      callTitle: title,
      connectSocket: () => connector(threadId),
      mic: (createMicStream ?? RecordMicStream.new)(),
      out: (createAudioOut ?? SoLoudAudioOut.new)(),
    );
    _activeCallThreadId = threadId;
    _closeActiveCall = showCallOverlay(
      context: context,
      session: talkSession,
      callTitle: title,
      includeIno: true,
      onClosed: () {
        if (_activeCallThreadId == threadId) {
          _activeCallThreadId = null;
          _closeActiveCall = null;
          _notify();
        }
      },
    );
    unawaited(talkSession.connect());
    _notify();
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
