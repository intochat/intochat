import 'dart:async';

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

/// Active full-duplex `/ai/talk` WebSocket voice session rendered over a thread.
final class ActiveVoiceTalkSession {
  const ActiveVoiceTalkSession({
    required this.threadId,
    required this.callTitle,
    required this.connect,
    required this.mic,
    required this.out,
  });

  final String threadId;
  final String callTitle;
  final Future<TalkSocket> Function() connect;
  final MicStream mic;
  final AudioOut out;
}

/// Unified call coordinator for [ChatWorkspaceWindow] (`DESIGN.md §13.5`).
///
/// Routes voice & video call requests through `CallApi.startCall`, launches
/// either `/ai/talk` [VoiceModeView] or LiveKit [showLiveKitCallOverlay] (with
/// minimized [UiCallPill] PiP), cleanly falls back on retired `direct_webrtc`
/// plans without throwing, and formats every error via [FriendlyErrorFormatter].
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
  ActiveVoiceTalkSession? _voiceSession;
  String? _activeCallThreadId;
  bool _disposed = false;

  bool get starting => _starting;
  FriendlyError? get callError => _callError;
  ActiveVoiceTalkSession? get voiceSession => _voiceSession;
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

  void closeVoiceSession() {
    if (_voiceSession == null) return;
    _voiceSession = null;
    _activeCallThreadId = null;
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

    final actionLabel = video ? 'start the video call' : 'start the voice call';
    final includeIno = thread.includeIno;
    final api = _resolvedCallApi;

    try {
      if (api == null) {
        if (!video && _canStartTalk(thread.threadId)) {
          _openVoiceTalk(thread.threadId, thread.title);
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
          showLiveKitCallOverlay(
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
                _notify();
              }
            },
          );
          return;

        case CallLaunchKind.websocketTalk:
        case CallLaunchKind.directWebRtc:
          // Legacy `direct_webrtc` cleanly falls back to `/ai/talk` when audio,
          // or surfaces a friendly notice when video is requested.
          if (!video && _canStartTalk(thread.threadId)) {
            _openVoiceTalk(thread.threadId, thread.title);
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

  void _openVoiceTalk(String threadId, String title) {
    final connector =
        talkConnector ??
        (id) {
          final uiClient = session!.client!;
          return uiClient.talk(id);
        };
    final mic = (createMicStream ?? RecordMicStream.new)();
    final out = (createAudioOut ?? SoLoudAudioOut.new)();
    _voiceSession = ActiveVoiceTalkSession(
      threadId: threadId,
      callTitle: title,
      connect: () => connector(threadId),
      mic: mic,
      out: out,
    );
    _activeCallThreadId = threadId;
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
