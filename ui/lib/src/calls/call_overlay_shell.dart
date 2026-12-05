import 'dart:async';

import 'package:flutter/material.dart';

import '../design/patterns/ui_call_pill.dart';
import 'call_api.dart';
import 'call_stage_view.dart';
import 'livekit_call_controller.dart';

/// Presentation state for an active call so users can minimize to a floating PiP bar
/// while continuing to browse Chat, Memory, or Studios.
enum CallPresentation {
  hidden,
  expanded,
  minimizedPip,
}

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
                child: IgnorePointer(
                  ignoring: isMinimized,
                  child: stageView,
                ),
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
  String? displayName,
  VoidCallback? onClosed,
}) {
  final callController = LiveKitCallController(
    api: api,
    conversationId: conversationId,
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
  unawaited(callController.connect(roomId: roomId, includeIno: includeIno));
  return close;
}
