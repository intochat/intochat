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

export 'mascot_persona.dart';

/// Canonical 8-state interactive persona model for Living Mascots (Ino, Sizzy, Yasya).
enum InoPersonaState {
  idle,
  listening,
  thinking,
  speaking,
  acting,
  happy,
  sleeping,
  error;

  /// Maps desktop [PresenceState] into the 8-state persona state machine.
  static InoPersonaState fromPresence(PresenceState state) => switch (state) {
    PresenceState.idle => InoPersonaState.idle,
    PresenceState.paused => InoPersonaState.sleeping,
    PresenceState.listening => InoPersonaState.listening,
    PresenceState.searching => InoPersonaState.thinking,
    PresenceState.waiting => InoPersonaState.speaking,
    PresenceState.working => InoPersonaState.acting,
    PresenceState.attention ||
    PresenceState.disconnected => InoPersonaState.error,
  };
}

/// Interactive state controller for [InoOrbV2] and Living Mascots.
class InoPersonaController extends ChangeNotifier {
  InoPersonaController({
    InoPersonaState initialState = InoPersonaState.idle,
    double initialAudioLevel = 0.0,
    MascotId initialMascot = MascotId.ino,
    bool initialMatchPersonalityFlavor = true,
  }) : _personaState = initialState,
       _audioLevel = initialAudioLevel.clamp(0.0, 1.0),
       _mascot = initialMascot,
       _matchPersonalityFlavor = initialMatchPersonalityFlavor;

  InoPersonaState _personaState;
  double _audioLevel;
  MascotId _mascot;
  bool _matchPersonalityFlavor;
  bool _hovered = false;
  bool _pressed = false;

  InoPersonaState get personaState => _personaState;
  double get audioLevel => _audioLevel;
  MascotId get mascot => _mascot;
  bool get matchPersonalityFlavor => _matchPersonalityFlavor;
  bool get hovered => _hovered;
  bool get pressed => _pressed;

  void setState(InoPersonaState next) {
    if (_personaState == next) return;
    _personaState = next;
    notifyListeners();
  }

  void setAudioLevel(double level) {
    final clamped = level.clamp(0.0, 1.0);
    if ((_audioLevel - clamped).abs() < 0.005) return;
    _audioLevel = clamped;
    notifyListeners();
  }

  void setMascot(MascotId next) {
    if (_mascot == next) return;
    _mascot = next;
    notifyListeners();
  }

  void setMatchPersonalityFlavor(bool enabled) {
    if (_matchPersonalityFlavor == enabled) return;
    _matchPersonalityFlavor = enabled;
    notifyListeners();
  }

  void setInteraction({bool? hovered, bool? pressed}) {
    final nextHover = hovered ?? _hovered;
    final nextPress = pressed ?? _pressed;
    if (nextHover == _hovered && nextPress == _pressed) return;
    _hovered = nextHover;
    _pressed = nextPress;
    notifyListeners();
  }
}

/// Living Mascot Orb v2: 8-state interactive animated companion supporting
/// Ino, Sizzy, and Yasya with 60fps Lottie assets, hybrid Dart micro-blink,
/// live voice [audioLevel] reactivity, cursor-proximity tilt, and
/// `UiMotion.effectiveDuration` reduced-motion freeze.
final class InoOrbV2 extends StatefulWidget {
  const InoOrbV2({
    super.key,
    this.state = PresenceState.idle,
    this.personaState,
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
  final MascotId mascot;
  final bool matchPersonalityFlavor;
  final InoPersonaController? controller;
  final double size;

  /// Normalized voice / mic amplitude in `0.0..1.0` for live listening/speaking pulse.
  final double audioLevel;
  final String? assetPath;
  final VoidCallback? onTap;
  final VoidCallback? onLongPress;
  final String semanticsId;

  InoPersonaState get effectivePersonaState =>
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
  State<InoOrbV2> createState() => _InoOrbV2State();
}

class _InoOrbV2State extends State<InoOrbV2>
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
  void didUpdateWidget(covariant InoOrbV2 oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.controller != widget.controller) {
      oldWidget.controller?.removeListener(_onControllerChanged);
      widget.controller?.addListener(_onControllerChanged);
    }
    if (oldWidget.state != widget.state ||
        oldWidget.personaState != widget.personaState ||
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

  @override
  Widget build(BuildContext context) {
    final persona = _personaState;
    final mascot = widget.effectiveMascot;
    final profile = MascotPersonas.of(mascot);
    final halo = InoOrbV2.personaColorFor(persona, mascot: mascot);
    final reducedMotion = _isReducedMotion(context);
    final clampedAudio = _audioLevel;
    final interactiveScale = _pressed
        ? 0.92
        : _hovered
        ? 1.06
        : 1.0;
    final blinkSquash = _microBlink && !reducedMotion ? 0.97 : 1.0;
    final totalScale = (interactiveScale + (clampedAudio * 0.12)) * blinkSquash;
    final resolvedAsset = widget.assetPath ?? profile.assetPathFor(persona);
    final statusLabel = profile.labelFor(
      persona,
      matchPersonalityFlavor: widget.effectiveMatchFlavor,
    );

    final tiltMatrix = Matrix4.identity();
    if (!reducedMotion && _cursorTilt != Offset.zero) {
      tiltMatrix
        ..setEntry(3, 2, 0.0015)
        ..rotateX(-_cursorTilt.dy * 0.16)
        ..rotateY(_cursorTilt.dx * 0.16);
    }

    return Semantics(
      identifier: widget.semanticsId,
      button: widget.onTap != null,
      label: '${profile.displayName} — $statusLabel',
      child: MouseRegion(
        onHover: (event) {
          if (reducedMotion) return;
          final half = widget.size / 2;
          if (half <= 0) return;
          final dx = ((event.localPosition.dx - half) / half).clamp(-1.0, 1.0);
          final dy = ((event.localPosition.dy - half) / half).clamp(-1.0, 1.0);
          setState(() => _cursorTilt = Offset(dx, dy));
        },
        onExit: (_) {
          if (_cursorTilt != Offset.zero) {
            setState(() => _cursorTilt = Offset.zero);
          }
        },
        child: NakedButton(
          onPressed: widget.onTap,
          onLongPress: widget.onLongPress,
          onHoverChange: (h) {
            if (_hovered != h) {
              setState(() => _hovered = h);
              widget.controller?.setInteraction(hovered: h);
            }
          },
          onPressChange: (p) {
            if (_pressed != p) {
              setState(() => _pressed = p);
              widget.controller?.setInteraction(pressed: p);
            }
          },
          child: Transform(
            alignment: Alignment.center,
            transform: tiltMatrix,
            child: AnimatedScale(
              scale: totalScale,
              duration: UiMotion.effectiveDuration(
                context,
                const Duration(milliseconds: 180),
              ),
              curve: Curves.easeOutCubic,
              child: TweenAnimationBuilder<Color?>(
                tween: ColorTween(end: halo),
                duration: UiMotion.effectiveDuration(
                  context,
                  const Duration(milliseconds: 280),
                ),
                builder: (context, animatedHalo, _) {
                  final activeColor = animatedHalo ?? halo;
                  return AnimatedBuilder(
                    animation: _pulse,
                    builder: (context, _) {
                      final wave =
                          math.sin(_pulse.value * math.pi * 2) * 0.5 + 0.5;
                      final glowSpread =
                          3.0 + (wave * 7.0) + (clampedAudio * 10.0);
                      return Container(
                        width: widget.size,
                        height: widget.size,
                        decoration: BoxDecoration(
                          shape: BoxShape.circle,
                          boxShadow: [
                            BoxShadow(
                              color: activeColor.withValues(
                                alpha: _hovered ? 0.5 : 0.36,
                              ),
                              blurRadius: 14 + glowSpread,
                              spreadRadius: glowSpread * 0.2,
                            ),
                          ],
                        ),
                        child: ClipOval(
                          child: Stack(
                            fit: StackFit.expand,
                            children: [
                              _FallbackSphereBackdrop(color: activeColor),
                              UiLottie(
                                key: ValueKey(resolvedAsset),
                                asset: resolvedAsset,
                                width: widget.size,
                                height: widget.size,
                                loop: persona != InoPersonaState.happy,
                                autoplay: !reducedMotion,
                                fallbackIcon: InoOrbV2.fallbackIconForPersona(
                                  persona,
                                ),
                                fallbackColor: UiColors.of(context).onAccent,
                              ),
                            ],
                          ),
                        ),
                      );
                    },
                  );
                },
              ),
            ),
          ),
        ),
      ),
    );
  }
}

final class _FallbackSphereBackdrop extends StatelessWidget {
  const _FallbackSphereBackdrop({required this.color});

  final Color color;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return DecoratedBox(
      decoration: BoxDecoration(
        shape: BoxShape.circle,
        gradient: RadialGradient(
          center: const Alignment(-0.3, -0.35),
          radius: 0.85,
          colors: [
            c.onAccent.withValues(alpha: 0.85),
            color.withValues(alpha: 0.88),
            color.withValues(alpha: 0.35),
            OrbPalette.coreBackdrop.withValues(alpha: 0.92),
          ],
          stops: const [0.0, 0.28, 0.68, 1.0],
        ),
      ),
    );
  }
}

/// Transparent-background flying companion overlay that smoothly flies
/// [InoOrbV2] to any target [position] with drag-to-move and a compact HUD pill.
final class InoFlyingOrbOverlay extends StatefulWidget {
  const InoFlyingOrbOverlay({
    super.key,
    required this.position,
    this.state = PresenceState.idle,
    this.mascot = MascotId.ino,
    this.matchPersonalityFlavor = true,
    this.orbSize = 76,
    this.audioLevel = 0.0,
    this.statusText,
    this.onTap,
    this.onPositionChanged,
  });

  final Offset position;
  final PresenceState state;
  final MascotId mascot;
  final bool matchPersonalityFlavor;
  final double orbSize;
  final double audioLevel;
  final String? statusText;
  final VoidCallback? onTap;
  final ValueChanged<Offset>? onPositionChanged;

  @override
  State<InoFlyingOrbOverlay> createState() => _InoFlyingOrbOverlayState();
}

class _InoFlyingOrbOverlayState extends State<InoFlyingOrbOverlay> {
  late Offset _pos = widget.position;
  bool _dragging = false;

  @override
  void didUpdateWidget(covariant InoFlyingOrbOverlay oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (!_dragging && oldWidget.position != widget.position) {
      _pos = widget.position;
    }
  }

  @override
  Widget build(BuildContext context) {
    final persona = InoPersonaState.fromPresence(widget.state);
    final halo = InoOrbV2.personaColorFor(persona, mascot: widget.mascot);
    final label =
        widget.statusText ??
        InoOrbV2.personaLabelFor(
          persona,
          mascot: widget.mascot,
          matchPersonalityFlavor: widget.matchPersonalityFlavor,
        );

    return LayoutBuilder(
      builder: (context, constraints) {
        final maxX = math.max(0.0, constraints.maxWidth - widget.orbSize);
        final maxY = math.max(0.0, constraints.maxHeight - widget.orbSize);
        final clampedX = _pos.dx.clamp(0.0, maxX);
        final clampedY = _pos.dy.clamp(0.0, maxY);

        return Stack(
          clipBehavior: Clip.none,
          children: [
            AnimatedPositioned(
              duration: _dragging
                  ? Duration.zero
                  : UiMotion.effectiveDuration(
                      context,
                      const Duration(milliseconds: 520),
                    ),
              curve: Curves.easeOutBack,
              left: clampedX,
              top: clampedY,
              child: GestureDetector(
                onPanStart: (_) => setState(() => _dragging = true),
                onPanUpdate: (details) {
                  setState(() {
                    _pos = Offset(
                      (_pos.dx + details.delta.dx).clamp(0.0, maxX),
                      (_pos.dy + details.delta.dy).clamp(0.0, maxY),
                    );
                  });
                },
                onPanEnd: (_) {
                  setState(() => _dragging = false);
                  widget.onPositionChanged?.call(_pos);
                },
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    InoOrbV2(
                      state: widget.state,
                      mascot: widget.mascot,
                      matchPersonalityFlavor: widget.matchPersonalityFlavor,
                      size: widget.orbSize,
                      audioLevel: widget.audioLevel,
                      onTap: widget.onTap,
                    ),
                    const SizedBox(height: 8),
                    Container(
                      padding: const EdgeInsets.symmetric(
                        horizontal: 10,
                        vertical: 4,
                      ),
                      decoration: BoxDecoration(
                        color: OrbPalette.labelPillBg,
                        borderRadius: BorderRadius.circular(999),
                        border: Border.all(color: halo.withValues(alpha: 0.55)),
                      ),
                      child: Text(
                        label,
                        style: UiType.textStyle(
                          11.5,
                          color: UiColors.of(context).onInk,
                          weight: FontWeight.w600,
                        ),
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ],
        );
      },
    );
  }
}
