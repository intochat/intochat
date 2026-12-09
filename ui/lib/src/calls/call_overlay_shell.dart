import 'dart:async';

import 'package:flutter/material.dart';

import '../core/friendly_error_formatter.dart';
import '../design/patterns/ui_call_pill.dart';
import '../widgets/voice/audio_out.dart';
import '../widgets/voice/mic_stream.dart';
import '../widgets/voice/talk_socket.dart';
import 'call_api.dart';
import 'call_stage_view.dart';
import 'livekit_call_controller.dart';
import 'talk_call_session_controller.dart';
import 'web_audio_unlock.dart';

/// Presentation state for an active call so users can minimize to a floating PiP bar
/// while continuing to browse Chat, Memory, or Studios.
enum CallPresentation { hidden, expanded, minimizedPip }

/// Shell-level controller tracking whether a call is expanded or minimized.
class CallOverlayController extends ChangeNotifier {
  CallPresentation _presentation = CallPresentation.hidden;
  String _callTitle = 'Call';
  bool _micEnabled = true;
  bool _cameraEnabled = false;

  CallPresentation get presentation => _presentation;
  String get callTitle => _callTitle;
  bool get micEnabled => _micEnabled;
  bool get cameraEnabled => _cameraEnabled;
  bool get isActive => _presentation != CallPresentation.hidden;

  void showExpanded({
    required String title,
    bool micEnabled = true,
    bool cameraEnabled = false,
  }) {
    _callTitle = title;
    _micEnabled = micEnabled;
    _cameraEnabled = cameraEnabled;
    _presentation = CallPresentation.expanded;
    notifyListeners();
  }

  void minimize() {
    if (_presentation == CallPresentation.expanded) {
      _presentation = CallPresentation.minimizedPip;
      notifyListeners();
    }
  }

  void expand() {
    if (_presentation == CallPresentation.minimizedPip) {
      _presentation = CallPresentation.expanded;
      notifyListeners();
    }
  }

  void updateMediaState({bool? micEnabled, bool? cameraEnabled}) {
    if (micEnabled != null) _micEnabled = micEnabled;
    if (cameraEnabled != null) _cameraEnabled = cameraEnabled;
    notifyListeners();
  }

  void hide() {
    _presentation = CallPresentation.hidden;
    notifyListeners();
  }
}

/// Floating compact call pill shown when a call is minimized (`DESIGN.md §13.5`,
/// matching `IcCallPill` in `intochat_design_ui` with Material hover tooltips).
class MinimizedCallPill extends StatelessWidget {
  const MinimizedCallPill({
    super.key,
    required this.title,
    this.durationLabel,
    required this.micEnabled,
    required this.onToggleMic,
    required this.onExpand,
    required this.onHangUp,
  });

  final String title;
  final String? durationLabel;
  final bool micEnabled;
  final VoidCallback onToggleMic;
  final VoidCallback onExpand;
  final VoidCallback onHangUp;

  @override
  Widget build(BuildContext context) => UiCallPill(
    title: title,
    durationLabel: durationLabel,
    micEnabled: micEnabled,
    onToggleMic: onToggleMic,
    onExpand: onExpand,
    onHangUp: onHangUp,
  );
}

String? _formatOverlayDuration(Duration elapsed) {
  if (elapsed <= Duration.zero) return null;
  final m = elapsed.inMinutes.remainder(60).toString().padLeft(2, '0');
  final s = elapsed.inSeconds.remainder(60).toString().padLeft(2, '0');
  return elapsed.inHours > 0 ? '${elapsed.inHours}:$m:$s' : '$m:$s';
}

/// Launches ANY unified [CallSessionController] (LiveKit voice/video or offline
/// `/ai/talk` fallback) inside the root [Overlay], hosting [CallStageView]
/// offstage across `expanded <-> minimizedPip` so timers and device selections
/// are preserved while the user browses Chat, Memory, or Studios.
VoidCallback showCallOverlay({
  required BuildContext context,
  required CallSessionController session,
  CallApi? api,
  String? callTitle,
  bool? includeIno,
  VoidCallback? onClosed,
}) {
  final overlay = Overlay.of(context, rootOverlay: true);
  final resolvedTitle = (callTitle != null && callTitle.trim().isNotEmpty)
      ? callTitle.trim()
      : session.callTitle;
  final presentation = CallOverlayController()
    ..showExpanded(
      title: resolvedTitle,
      micEnabled: session.isMicEnabled,
      cameraEnabled: session.isCameraEnabled,
    );

  late final OverlayEntry entry;
  var closing = false;

  Future<void> closeCall() async {
    if (closing) return;
    closing = true;
    await session.disconnect();
    presentation.hide();
    if (entry.mounted) {
      entry.remove();
    }
    session.dispose();
    presentation.dispose();
    onClosed?.call();
  }

  // Keep CallStageView mounted across expanded <-> minimizedPip transitions
  // so MediaDeviceController selections and call timer state are never lost.
  final stageView = CallStageView(
    session: session,
    api: api,
    callTitle: resolvedTitle,
    includeIno: includeIno,
    onMinimize: presentation.minimize,
    onClose: closeCall,
  );

  entry = OverlayEntry(
    builder: (ctx) => ListenableBuilder(
      listenable: Listenable.merge([presentation, session]),
      builder: (ctx, _) {
        final isMinimized =
            presentation.presentation == CallPresentation.minimizedPip;
        return Stack(
          fit: StackFit.expand,
          children: [
            Positioned.fill(
              child: Offstage(
                offstage: isMinimized,
                child: IgnorePointer(ignoring: isMinimized, child: stageView),
              ),
            ),
            if (isMinimized)
              Positioned(
                right: 20,
                bottom: 48,
                child: MinimizedCallPill(
                  title: resolvedTitle,
                  durationLabel: session.isConnected
                      ? _formatOverlayDuration(session.elapsed)
                      : null,
                  micEnabled: session.isMicEnabled,
                  onToggleMic: () => unawaited(session.toggleMic()),
                  onExpand: presentation.expand,
                  onHangUp: () => unawaited(closeCall()),
                ),
              ),
          ],
        );
      },
    ),
  );

  overlay.insert(entry);
  return () => unawaited(closeCall());
}

/// Launches a LiveKit voice or video call inside the root [Overlay] via [showCallOverlay].
VoidCallback showLiveKitCallOverlay({
  required BuildContext context,
  required CallApi api,
  required String conversationId,
  required String callTitle,
  bool includeIno = true,
  bool initialVideoEnabled = false,
  String? roomId,
  String? hostBrain,
  String? conversationHost,
  String? inviteCode,
  String? displayName,
  VoidCallback? onClosed,
}) {
  final callController = LiveKitCallController(
    api: api,
    conversationId: conversationId,
    hostBrain: hostBrain,
    conversationHost: conversationHost,
    callTitle: callTitle,
    initialVideoEnabled: initialVideoEnabled,
    displayName: displayName,
  );

  final close = showCallOverlay(
    context: context,
    session: callController,
    api: api,
    callTitle: callTitle,
    includeIno: includeIno,
    onClosed: onClosed,
  );
  unawaited(
    callController.connect(
      roomId: roomId,
      inviteCode: inviteCode,
      includeIno: includeIno,
    ),
  );
  return close;
}

/// Launches an offline/local `/ai/talk` WebSocket call inside the root [Overlay].
VoidCallback showVoiceTalkOverlay({
  required BuildContext context,
  required String conversationId,
  required String callTitle,
  required Future<TalkSocket> Function(String conversationId) connectSocket,
  MicStream Function()? createMicStream,
  AudioOut Function()? createAudioOut,
  VoidCallback? onClosed,
}) {
  final talkSession = TalkCallSessionController(
    conversationId: conversationId,
    callTitle: callTitle,
    connectSocket: () => connectSocket(conversationId),
    mic: (createMicStream ?? RecordMicStream.new)(),
    out: (createAudioOut ?? SoLoudAudioOut.new)(),
  );
  final close = showCallOverlay(
    context: context,
    session: talkSession,
    callTitle: callTitle,
    includeIno: true,
    onClosed: onClosed,
  );
  unawaited(talkSession.connect());
  return close;
}

/// Shared call-plan negotiation & overlay launcher used by both [ChatCallCoordinator]
/// and [ConversationView] (`primeWebAudioFromUserGesture` -> `CallApi.startCall` ->
/// `CallLaunchKind` routing -> `FriendlyErrorFormatter`).
Future<({VoidCallback? closeHandle, FriendlyError? error})> executeCallLaunch({
  required BuildContext context,
  required CallApi? api,
  required String? conversationId,
  required String callTitle,
  required bool videoEnabled,
  required bool includeIno,
  String mode = 'auto',
  String? hostBrain,
  String? conversationHost,
  String? roomId,
  String? displayName,
  String? talkFallbackId,
  Future<TalkSocket> Function(String conversationId)? talkConnector,
  MicStream Function()? createMicStream,
  AudioOut Function()? createAudioOut,
  bool errorWhenNoApi = false,
  VoidCallback? onClosed,
}) async {
  primeWebAudioFromUserGesture();
  final actionLabel = videoEnabled
      ? 'start the video call'
      : 'start the voice call';

  VoidCallback? tryOpenTalk(String? id) {
    final target = id ?? conversationId;
    if (videoEnabled || talkConnector == null || target == null) return null;
    return showVoiceTalkOverlay(
      context: context,
      conversationId: target,
      callTitle: callTitle,
      connectSocket: talkConnector,
      createMicStream: createMicStream,
      createAudioOut: createAudioOut,
      onClosed: onClosed,
    );
  }

  if (api == null) {
    final close = tryOpenTalk(talkFallbackId);
    if (close != null || !errorWhenNoApi) {
      return (closeHandle: close, error: null);
    }
    return (
      closeHandle: null,
      error: FriendlyErrorFormatter.format(
        StateError('Calls are not connected for this session.'),
        action: actionLabel,
      ),
    );
  }

  if (conversationId == null || conversationId.trim().isEmpty) {
    return (
      closeHandle: null,
      error: FriendlyErrorFormatter.format(
        'Conversation ID is missing. Reopen this chat and try again.',
        action: actionLabel,
      ),
    );
  }

  try {
    if (roomId != null && roomId.trim().isNotEmpty) {
      if (!context.mounted) return (closeHandle: null, error: null);
      return (
        closeHandle: showLiveKitCallOverlay(
          context: context,
          api: api,
          conversationId: conversationId,
          callTitle: callTitle,
          roomId: roomId.trim(),
          hostBrain: hostBrain,
          conversationHost: conversationHost ?? hostBrain,
          includeIno: includeIno,
          initialVideoEnabled: videoEnabled,
          displayName: displayName,
          onClosed: onClosed,
        ),
        error: null,
      );
    }

    final plan = await api.startCall(
      conversationId: conversationId,
      mode: mode,
      includeIno: includeIno,
      videoEnabled: videoEnabled,
      hostBrain: hostBrain,
    );
    if (!context.mounted) return (closeHandle: null, error: null);

    switch (plan.launchKind) {
      case CallLaunchKind.peerRoom:
        return (
          closeHandle: showLiveKitCallOverlay(
            context: context,
            api: api,
            conversationId: conversationId,
            callTitle: callTitle,
            roomId: plan.roomId,
            hostBrain: plan.hostBrain ?? hostBrain,
            conversationHost:
                plan.conversationBrain ?? conversationHost ?? hostBrain,
            includeIno: plan.includeIno,
            initialVideoEnabled: videoEnabled || plan.videoEnabled,
            displayName: displayName,
            onClosed: onClosed,
          ),
          error: null,
        );

      case CallLaunchKind.websocketTalk:
      case CallLaunchKind.directWebRtc:
        final close = tryOpenTalk(talkFallbackId);
        if (close != null) return (closeHandle: close, error: null);
        return (
          closeHandle: null,
          error: FriendlyError(
            summary: videoEnabled
                ? 'Video calls need a live room connection. Try a voice call instead.'
                : 'Direct cloud voice is unavailable in this view. Try starting a local voice or video call.',
            technicalDetails: 'Launch plan: ${plan.kind}',
          ),
        );

      case CallLaunchKind.unavailable:
      case CallLaunchKind.unknown:
        final reason = plan.unavailableReason?.trim();
        return (
          closeHandle: null,
          error: FriendlyError(
            summary: (reason != null && reason.isNotEmpty)
                ? reason
                : 'Calling is currently unavailable.',
            technicalDetails: plan.launchKind == CallLaunchKind.unknown
                ? 'Unexpected launch plan: ${plan.kind}'
                : null,
          ),
        );
    }
  } catch (error) {
    return (
      closeHandle: null,
      error: FriendlyErrorFormatter.format(error, action: actionLabel),
    );
  }
}
