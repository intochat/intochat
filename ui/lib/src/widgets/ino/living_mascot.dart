import 'dart:async';
import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../primitives/core/transition_primitives.dart';
import '../../primitives/feedback/ui_lottie.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/icons/scene_palette.dart';
import '../../theme/mix/ui_theme.dart';
import 'mascot_persona.dart';
import 'mascot_state_catalog.dart';

export 'mascot_persona.dart';
export 'mascot_state_catalog.dart';

part 'living_mascot_persona.dart';
part 'living_mascot_build.dart';
part 'living_mascot_overlay.dart';

final class LivingMascot extends StatefulWidget {
  const LivingMascot({
    super.key,
    this.state = PresenceState.idle,
    this.personaState,
    this.assistantState,
    this.mascot = MascotId.ino,
    this.matchPersonalityFlavor = true,
    this.controller,
    this.size = 84,
    this.audioLevel = 0.0,
    this.assetPath,
    this.onTap,
    this.onLongPress,
    this.semanticsId = 'ino:orb-v2',
  });

  final PresenceState state;
  final InoPersonaState? personaState;
  final MascotAssistantState? assistantState;
  final MascotId mascot;
  final bool matchPersonalityFlavor;
  final InoPersonaController? controller;
  final double size;

  final double audioLevel;
  final String? assetPath;
  final VoidCallback? onTap;
  final VoidCallback? onLongPress;
  final String semanticsId;

  InoPersonaState get effectivePersonaState =>
      assistantState?.baseExpression ??
      controller?.personaState ??
      personaState ??
      InoPersonaState.fromPresence(state);

  MascotId get effectiveMascot => controller?.mascot ?? mascot;

  bool get effectiveMatchFlavor =>
      controller?.matchPersonalityFlavor ?? matchPersonalityFlavor;

  static Color personaColorFor(
    InoPersonaState state, {
    MascotId mascot = MascotId.ino,
  }) => switch (state) {
    InoPersonaState.idle => MascotPersonas.of(mascot).accentColor,
    InoPersonaState.listening => OrbPalette.listening,
    InoPersonaState.thinking => OrbPalette.searching,
    InoPersonaState.speaking => OrbPalette.waiting,
    InoPersonaState.acting => OrbPalette.working,
    InoPersonaState.happy => MascotPersonas.of(mascot).accentColor,
    InoPersonaState.sleeping => OrbPalette.paused,
    InoPersonaState.error => OrbPalette.attention,
  };

  static String personaLabelFor(
    InoPersonaState state, {
    MascotId mascot = MascotId.ino,
    bool matchPersonalityFlavor = true,
  }) =>
      MascotPersonas.of(mascot)
          .labelFor(state, matchPersonalityFlavor: matchPersonalityFlavor);

  static String defaultAssetFor(
    PresenceState state, {
    MascotId mascot = MascotId.ino,
  }) =>
      MascotPersonas.of(mascot)
          .assetPathFor(InoPersonaState.fromPresence(state));

  static String fallbackIconForPersona(InoPersonaState state) =>
      switch (state) {
        InoPersonaState.idle => 'sparkles',
        InoPersonaState.listening => 'mic',
        InoPersonaState.thinking => 'search',
        InoPersonaState.speaking => 'volume-2',
        InoPersonaState.acting => 'loader-circle',
        InoPersonaState.happy => 'heart',
        InoPersonaState.sleeping => 'moon',
        InoPersonaState.error => 'triangle-alert',
      };

  static String fallbackIconFor(PresenceState state) =>
      fallbackIconForPersona(InoPersonaState.fromPresence(state));

  static Color haloColorFor(PresenceState state) => switch (state) {
    PresenceState.idle => OrbPalette.idle,
    PresenceState.listening => OrbPalette.listening,
    PresenceState.working => OrbPalette.working,
    PresenceState.searching => OrbPalette.searching,
    PresenceState.waiting => OrbPalette.waiting,
    PresenceState.paused => OrbPalette.paused,
    PresenceState.attention => OrbPalette.attention,
    PresenceState.disconnected => OrbPalette.disconnected,
  };

  static String labelFor(PresenceState state) =>
      MascotPersonas.neutralLabelFor(InoPersonaState.fromPresence(state));

  @override
  State<LivingMascot> createState() => _LivingMascotState();
}

class _LivingMascotState extends State<LivingMascot>
    with SingleTickerProviderStateMixin {
  bool _hovered = false;
  bool _pressed = false;
  bool _microBlink = false;
  Offset _cursorTilt = Offset.zero;
  Timer? _blinkTimer;

  late final AnimationController _pulse = AnimationController(
    vsync: this,
    duration: const Duration(milliseconds: 2400),
  );

  bool get _isTestBinding =>
      WidgetsBinding.instance.runtimeType.toString().contains('Test');

  InoPersonaState get _personaState => widget.effectivePersonaState;
  double get _audioLevel =>
      (widget.controller?.audioLevel ?? widget.audioLevel).clamp(0.0, 1.0);

  @override
  void initState() {
    super.initState();
    widget.controller?.addListener(_onControllerChanged);
  }

  void _onControllerChanged() {
    if (!mounted) return;
    _syncMotion();
    setState(() {});
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    _syncMotion();
  }

  @override
  void didUpdateWidget(covariant LivingMascot oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.controller != widget.controller) {
      oldWidget.controller?.removeListener(_onControllerChanged);
      widget.controller?.addListener(_onControllerChanged);
    }
    if (oldWidget.state != widget.state ||
        oldWidget.personaState != widget.personaState ||
        oldWidget.assistantState != widget.assistantState ||
        oldWidget.mascot != widget.mascot ||
        oldWidget.controller != widget.controller) {
      _syncMotion();
    }
  }

  bool _isReducedMotion(BuildContext context) =>
      UiMotion.effectiveDuration(context, const Duration(milliseconds: 100)) ==
      Duration.zero;

  void _syncMotion() {
    final reducedMotion = _isReducedMotion(context);
    _pulse.duration = switch (_personaState) {
      InoPersonaState.thinking ||
      InoPersonaState.acting => const Duration(milliseconds: 1400),
      InoPersonaState.listening ||
      InoPersonaState.speaking => const Duration(milliseconds: 1600),
      InoPersonaState.happy => const Duration(milliseconds: 1100),
      InoPersonaState.sleeping => const Duration(milliseconds: 4000),
      InoPersonaState.error => const Duration(milliseconds: 900),
      InoPersonaState.idle => const Duration(milliseconds: 3200),
    };
    final shouldAnimate =
        !reducedMotion &&
        !_isTestBinding &&
        _personaState != InoPersonaState.error &&
        !(_personaState == InoPersonaState.idle && _audioLevel < 0.01);
    if (shouldAnimate) {
      if (!_pulse.isAnimating) _pulse.repeat();
    } else {
      _pulse.stop();
      _pulse.value = 0.25;
    }
    _syncBlinkTimer(reducedMotion);
  }

  void _syncBlinkTimer(bool reducedMotion) {
    _blinkTimer?.cancel();
    _blinkTimer = null;
    if (reducedMotion ||
        _isTestBinding ||
        _personaState != InoPersonaState.idle) {
      if (_microBlink) setState(() => _microBlink = false);
      return;
    }
    _blinkTimer = Timer.periodic(const Duration(milliseconds: 4200), (_) {
      if (!mounted) return;
      setState(() => _microBlink = true);
      Future<void>.delayed(const Duration(milliseconds: 130), () {
        if (mounted) setState(() => _microBlink = false);
      });
    });
  }

  @override
  void dispose() {
    _blinkTimer?.cancel();
    widget.controller?.removeListener(_onControllerChanged);
    _pulse.dispose();
    super.dispose();
  }

  void _rebuild(VoidCallback fn) => setState(fn);

  @override
  Widget build(BuildContext context) => _buildMascot(context);
}
