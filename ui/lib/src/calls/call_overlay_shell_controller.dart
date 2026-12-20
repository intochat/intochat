part of 'call_overlay_shell.dart';

enum CallPresentation { hidden, expanded, minimizedPip }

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
