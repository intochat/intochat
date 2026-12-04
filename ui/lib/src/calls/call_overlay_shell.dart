import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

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
    required this.micEnabled,
    required this.onToggleMic,
    required this.onExpand,
    required this.onHangUp,
  });

  final String title;
  final bool micEnabled;
  final VoidCallback onToggleMic;
  final VoidCallback onExpand;
  final VoidCallback onHangUp;

  @override
  Widget build(BuildContext context) {
    return Material(
      elevation: 8,
      borderRadius: BorderRadius.circular(28),
      color: const Color(0xFF17140F),
      child: InkWell(
        onTap: onExpand,
        borderRadius: BorderRadius.circular(28),
        child: Padding(
          padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 8),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              const Icon(LucideIcons.radio, color: Color(0xFF12A150), size: 16),
              const SizedBox(width: 8),
              ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: 160),
                child: Text(
                  title,
                  overflow: TextOverflow.ellipsis,
                  style: const TextStyle(
                    color: Colors.white,
                    fontSize: 13,
                    fontWeight: FontWeight.w600,
                  ),
                ),
              ),
              const SizedBox(width: 8),
              IconButton(
                tooltip: micEnabled ? 'Mute microphone' : 'Unmute microphone',
                icon: Icon(
                  micEnabled ? LucideIcons.mic : LucideIcons.micOff,
                  color: micEnabled ? Colors.white : Colors.redAccent,
                  size: 18,
                ),
                onPressed: onToggleMic,
                visualDensity: VisualDensity.compact,
              ),
              IconButton(
                tooltip: 'Expand call',
                icon: const Icon(LucideIcons.maximize2, color: Colors.white, size: 18),
                onPressed: onExpand,
                visualDensity: VisualDensity.compact,
              ),
              IconButton(
                tooltip: 'End call',
                icon: const Icon(LucideIcons.phoneOff, color: Colors.redAccent, size: 18),
                onPressed: onHangUp,
                visualDensity: VisualDensity.compact,
              ),
            ],
          ),
        ),
      ),
    );
  }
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
  }

  entry = OverlayEntry(
    builder: (ctx) => ListenableBuilder(
      listenable: Listenable.merge([presentation, callController]),
      builder: (ctx, _) {
        if (presentation.presentation == CallPresentation.minimizedPip) {
          return Positioned(
            right: 20,
            bottom: 20,
            child: MinimizedCallPill(
              title: callTitle,
              micEnabled: callController.isMicEnabled,
              onToggleMic: callController.toggleMic,
              onExpand: presentation.expand,
              onHangUp: closeCall,
            ),
          );
        }
        return Positioned.fill(
          child: VideoCallView(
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
          ),
        );
      },
    ),
  );

  overlay.insert(entry);
  callController.connect(roomId: roomId, includeIno: includeIno);
}
