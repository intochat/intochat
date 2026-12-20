part of 'host_tray_and_orb_controller.dart';

class InoCompanionOrbApp extends StatefulWidget {
  const InoCompanionOrbApp({
    super.key,
    this.state = InoPersonaState.idle,
    this.mascotId = 'ino',
    this.stateName,
    this.audioLevel = 0.0,
    this.activeToolLabel,
    this.channel = kHostShellChannel,
    this.onTap,
    this.onSecondaryTap,
  });

  final InoPersonaState state;
  final String mascotId;
  final String? stateName;
  final double audioLevel;
  final String? activeToolLabel;
  final MethodChannel channel;
  final VoidCallback? onTap;
  final VoidCallback? onSecondaryTap;

  @override
  State<InoCompanionOrbApp> createState() => _InoCompanionOrbAppState();
}

class _InoCompanionOrbAppState extends State<InoCompanionOrbApp> {
  late String _mascotId;
  late String _stateName;
  late double _audioLevel;
  String? _activeToolLabel;

  @override
  void initState() {
    super.initState();
    _mascotId = HostTrayAndOrbController.normalizeMascotId(widget.mascotId);
    _stateName = widget.stateName ?? widget.state.name;
    _audioLevel = widget.audioLevel;
    _activeToolLabel = widget.activeToolLabel;
    widget.channel.setMethodCallHandler(_handleOrbNativeCall);
  }

  @override
  void didUpdateWidget(covariant InoCompanionOrbApp oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.channel != widget.channel) {
      oldWidget.channel.setMethodCallHandler(null);
      widget.channel.setMethodCallHandler(_handleOrbNativeCall);
    }
    if (oldWidget.mascotId != widget.mascotId) {
      _mascotId = HostTrayAndOrbController.normalizeMascotId(widget.mascotId);
    }
    if (oldWidget.stateName != widget.stateName ||
        oldWidget.state != widget.state) {
      _stateName = widget.stateName ?? widget.state.name;
    }
    if (oldWidget.audioLevel != widget.audioLevel) {
      _audioLevel = widget.audioLevel;
    }
    if (oldWidget.activeToolLabel != widget.activeToolLabel) {
      _activeToolLabel = widget.activeToolLabel;
    }
  }

  @override
  void dispose() {
    widget.channel.setMethodCallHandler(null);
    super.dispose();
  }

  Future<dynamic> _handleOrbNativeCall(MethodCall call) async {
    final args = call.arguments;
    final method = call.method == 'onHostCommand' && args is Map
        ? (args['command'] as String? ?? '')
        : call.method;
    if (!mounted) return;
    switch (method) {
      case 'switchMascot':
      case 'setMascot':
        final raw = args is Map
            ? (args['mascot'] ?? args['mascotId']) as String?
            : null;
        if (raw != null && raw.isNotEmpty) {
          setState(
            () => _mascotId = HostTrayAndOrbController.normalizeMascotId(raw),
          );
        }
      case 'onCompanionState':
      case 'pushCompanionState':
        if (args is Map) {
          setState(() {
            final rawMascot =
                (args['mascot'] ?? args['persona'] ?? args['mascotId'])
                    as String?;
            if (rawMascot != null && rawMascot.isNotEmpty) {
              _mascotId = HostTrayAndOrbController.normalizeMascotId(rawMascot);
            }
            final rawState = args['state'] as String?;
            if (rawState != null && rawState.isNotEmpty) {
              _stateName = rawState;
            }
            final rawAudio = args['audioLevel'];
            if (rawAudio is num) {
              _audioLevel = rawAudio.toDouble().clamp(0.0, 1.0);
            }
            _activeToolLabel = args['activeToolLabel'] as String?;
          });
        }
    }
  }

  void _invokeSafe(String method, [Map<String, Object?>? args]) {
    widget.channel.invokeMethod<void>(method, args).catchError((_) {});
  }

  void _handleSwitchMascot(String id) {
    final normalized = HostTrayAndOrbController.normalizeMascotId(id);
    setState(() => _mascotId = normalized);
    _invokeSafe('setMascot', {'mascot': normalized});
    _invokeSafe('switchMascot', {'mascot': normalized});
  }

  void _handleOpenChat() {
    if (widget.onTap != null) {
      widget.onTap!();
      return;
    }
    _invokeSafe('openChat');
  }

  void _handleStartVoice() {
    setState(() {
      _stateName = _stateName == 'listening' ? 'idle' : 'listening';
    });
    if (widget.onSecondaryTap != null) {
      widget.onSecondaryTap!();
      return;
    }
    _invokeSafe('startVoiceRecord');
  }

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      debugShowCheckedModeBanner: false,
      theme: ThemeData(
        canvasColor: Colors.transparent,
        scaffoldBackgroundColor: Colors.transparent,
      ),
      home: Scaffold(
        backgroundColor: Colors.transparent,
        body: Center(
          child: CompanionMascotWidget(
            mascotId: _mascotId,
            stateName: _stateName,
            audioLevel: _audioLevel,
            activeToolLabel: _activeToolLabel,
            onOpenChat: _handleOpenChat,
            onSubmitPrompt: (prompt) =>
                _invokeSafe('focusMainWindow', {'prompt': prompt}),
            onResizeWindow: (size) => _invokeSafe('setOrbWindowSize', {
              'width': size.width.round(),
              'height': size.height.round(),
            }),
            onStartDrag: () => _invokeSafe('startOrbDrag'),
            onStartVoice: _handleStartVoice,
            onSwitchMascot: _handleSwitchMascot,
            onSleep: () => setState(() => _stateName = 'sleeping'),
            onHideToTray: () => _invokeSafe('setCompanionOrbVisible', {
              'visible': false,
              'enabled': false,
            }),
            onOpenSettings: () => _invokeSafe('openSettings'),
            onSnapToEdge: (offset) => _invokeSafe('snapOrbToEdge', {
              'dx': offset.dx,
              'dy': offset.dy,
            }),
          ),
        ),
      ),
    );
  }
}
