import 'package:flutter/material.dart';

import '../design/patterns/ui_call_pill.dart';
import 'call_api.dart';
import 'livekit_call_controller.dart';
import 'video_call_view.dart';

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

/// Floating compact call pill shown when a call is minimized.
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

/// Launches a LiveKit voice or video call inside the root [Overlay] so the user can
/// minimize it into [MinimizedCallPill] and keep using Chat, Memory, or Studios.
void showLiveKitCallOverlay({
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
  final overlay = Overlay.of(context, rootOverlay: true);
  final callController = LiveKitCallController(
    api: api,
    conversationId: conversationId,
    initialVideoEnabled: initialVideoEnabled,
    displayName: displayName,
  );
  final presentation = CallOverlayController()
    ..showExpanded(
      title: callTitle,
      micEnabled: true,
      cameraEnabled: initialVideoEnabled,
    );

  late final OverlayEntry entry;
  var closing = false;

  Future<void> closeCall() async {
    if (closing) return;
    closing = true;
    await callController.disconnect();
    presentation.hide();
    if (entry.mounted) {
      entry.remove();
    }
    callController.dispose();
    presentation.dispose();
    onClosed?.call();
  }

  // Keep VideoCallView mounted across expanded <-> minimizedPip transitions
  // so MediaDeviceController selections and call timer state are never lost.
  final videoCallView = VideoCallView(
    api: api,
    conversationId: conversationId,
    callTitle: callTitle,
    roomId: roomId,
    includeIno: includeIno,
    initialVideoEnabled: initialVideoEnabled,
    displayName: displayName,
    controller: callController,
    onMinimize: presentation.minimize,
    onClose: closeCall,
  );

  entry = OverlayEntry(
    builder: (ctx) => ListenableBuilder(
      listenable: Listenable.merge([presentation, callController]),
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
                  child: videoCallView,
                ),
              ),
            ),
            if (isMinimized)
              Positioned(
                right: 20,
                bottom: 48,
                child: MinimizedCallPill(
                  title: callTitle,
                  durationLabel: callController.isConnected
                      ? _formatOverlayDuration(callController.elapsed)
                      : null,
                  micEnabled: callController.isMicEnabled,
                  onToggleMic: callController.toggleMic,
                  onExpand: presentation.expand,
                  onHangUp: closeCall,
                ),
              ),
          ],
        );
      },
    ),
  );

  overlay.insert(entry);
  callController.connect(roomId: roomId, includeIno: includeIno);
}
