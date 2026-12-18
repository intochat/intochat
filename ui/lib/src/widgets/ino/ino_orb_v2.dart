import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../primitives/core/transition_primitives.dart';
import '../../primitives/feedback/ui_lottie.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/icons/scene_palette.dart';
import '../../theme/mix/ui_theme.dart';

/// Canonical 6-state interactive persona model for Ino.
enum InoPersonaState {
  idle,
  listening,
  thinking,
  speaking,
  acting,
  error;

  /// Maps desktop [PresenceState] into the 6-state persona state machine.
  static InoPersonaState fromPresence(PresenceState state) => switch (state) {
    PresenceState.idle || PresenceState.paused => InoPersonaState.idle,
    PresenceState.listening => InoPersonaState.listening,
    PresenceState.searching => InoPersonaState.thinking,
    PresenceState.waiting => InoPersonaState.speaking,
    PresenceState.working => InoPersonaState.acting,
    PresenceState.attention ||
    PresenceState.disconnected => InoPersonaState.error,
  };
}

/// Rive-ready state machine controller abstraction for [InoOrbV2].
///
/// Drives the lightweight native painter today and exposes the exact state
/// machine inputs (`stateIndex`, `audioLevel`, `hovered`, `pressed`) needed
/// to drop in a `.riv` artboard without changing callers.
class InoPersonaController extends ChangeNotifier {
  InoPersonaController({
    InoPersonaState initialState = InoPersonaState.idle,
    double initialAudioLevel = 0.0,
    this.riveStateMachineName = 'InoPersonaSM',
  }) : _personaState = initialState,
       _audioLevel = initialAudioLevel.clamp(0.0, 1.0);

  final String riveStateMachineName;
  InoPersonaState _personaState;
  double _audioLevel;
  bool _hovered = false;
  bool _pressed = false;

  InoPersonaState get personaState => _personaState;
  double get audioLevel => _audioLevel;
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

  void setInteraction({bool? hovered, bool? pressed}) {
    final nextHover = hovered ?? _hovered;
    final nextPress = pressed ?? _pressed;
    if (nextHover == _hovered && nextPress == _pressed) return;
    _hovered = nextHover;
    _pressed = nextPress;
    notifyListeners();
  }

  /// Snapshot of state-machine inputs for a Rive runtime adapter.
  Map<String, Object> riveInputs() => {
    'stateIndex': _personaState.index,
    'stateName': _personaState.name,
    'audioLevel': _audioLevel,
    'hovered': _hovered,
    'pressed': _pressed,
  };
}

/// S10 — Ino Orb v2: fluid 6-state interactive animated persona (`idle`,
/// `listening`, `thinking`, `speaking`, `acting`, `error`) with smooth state
/// transitions, live voice [audioLevel] (0..1) reactivity, hover/press
/// feedback, and Rive-ready [InoPersonaController] abstraction.
final class InoOrbV2 extends StatefulWidget {
  const InoOrbV2({
    super.key,
    this.state = PresenceState.idle,
    this.personaState,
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

  static Color personaColorFor(InoPersonaState state) => switch (state) {
    InoPersonaState.idle => OrbPalette.idle,
    InoPersonaState.listening => OrbPalette.listening,
    InoPersonaState.thinking => OrbPalette.searching,
    InoPersonaState.speaking => OrbPalette.waiting,
    InoPersonaState.acting => OrbPalette.working,
    InoPersonaState.error => OrbPalette.attention,
  };

  static String personaLabelFor(InoPersonaState state) => switch (state) {
    InoPersonaState.idle => 'Ready',
    InoPersonaState.listening => 'Listening…',
    InoPersonaState.thinking => 'Thinking…',
    InoPersonaState.speaking => 'Speaking',
    InoPersonaState.acting => 'Working…',
    InoPersonaState.error => 'Needs attention',
  };

  static String defaultAssetFor(PresenceState state) => switch (state) {
    PresenceState.idle ||
    PresenceState.paused ||
    PresenceState.disconnected => 'assets/lottie/ino_idle.json',
    PresenceState.listening => 'assets/lottie/ino_listening.json',
    PresenceState.working ||
    PresenceState.searching => 'assets/lottie/ino_thinking.json',
    PresenceState.waiting ||
    PresenceState.attention => 'assets/lottie/ino_speaking.json',
  };

  static String fallbackIconFor(PresenceState state) => switch (state) {
    PresenceState.idle => 'sparkles',
    PresenceState.listening => 'mic',
    PresenceState.working => 'loader-circle',
    PresenceState.searching => 'search',
    PresenceState.waiting => 'hand',
    PresenceState.attention => 'triangle-alert',
    PresenceState.paused => 'pause',
    PresenceState.disconnected => 'wifi-off',
  };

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

  static String labelFor(PresenceState state) => switch (state) {
    PresenceState.idle => 'Ready',
    PresenceState.listening => 'Listening…',
    PresenceState.working => 'Working…',
    PresenceState.searching => 'Searching…',
    PresenceState.waiting => 'Waiting for you',
    PresenceState.paused => 'Paused',
    PresenceState.attention => 'Needs attention',
    PresenceState.disconnected => 'Disconnected',
  };

  @override
  State<InoOrbV2> createState() => _InoOrbV2State();
}

class _InoOrbV2State extends State<InoOrbV2>
    with SingleTickerProviderStateMixin {
  bool _hovered = false;
  bool _pressed = false;
  late final AnimationController _pulse = AnimationController(
    vsync: this,
    duration: const Duration(milliseconds: 2400),
  );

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
    _syncPulse();
    setState(() {});
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    _syncPulse();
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
        oldWidget.controller != widget.controller) {
      _syncPulse();
    }
  }

  void _syncPulse() {
    final reducedMotion =
        UiMotion.effectiveDuration(
          context,
          const Duration(milliseconds: 100),
        ) ==
        Duration.zero;
    _pulse.duration = switch (_personaState) {
      InoPersonaState.thinking ||
      InoPersonaState.acting => const Duration(milliseconds: 1400),
      InoPersonaState.listening ||
      InoPersonaState.speaking => const Duration(milliseconds: 1600),
      InoPersonaState.error => const Duration(milliseconds: 900),
      InoPersonaState.idle => const Duration(milliseconds: 3200),
    };
    final shouldAnimate =
        !reducedMotion &&
        _personaState != InoPersonaState.error &&
        !(_personaState == InoPersonaState.idle && _audioLevel < 0.01);
    if (shouldAnimate) {
      if (!_pulse.isAnimating) _pulse.repeat();
    } else {
      _pulse.stop();
      _pulse.value = 0.25;
    }
  }

  @override
  void dispose() {
    widget.controller?.removeListener(_onControllerChanged);
    _pulse.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final persona = _personaState;
    final halo = InoOrbV2.personaColorFor(persona);
    final clampedAudio = _audioLevel;
    final interactiveScale = _pressed
        ? 0.92
        : _hovered
        ? 1.06
        : 1.0;
    final totalScale = interactiveScale + (clampedAudio * 0.12);

    return Semantics(
      identifier: widget.semanticsId,
      button: widget.onTap != null,
      label: 'Ino Orb — ${InoOrbV2.personaLabelFor(persona)}',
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
                  final wave = math.sin(_pulse.value * math.pi * 2) * 0.5 + 0.5;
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
                      child: widget.assetPath != null
                          ? Stack(
                              fit: StackFit.expand,
                              children: [
                                _FallbackSphereBackdrop(
                                  color: activeColor,
                                  state: widget.state,
                                ),
                                UiLottie(
                                  key: ValueKey(widget.assetPath),
                                  asset: widget.assetPath!,
                                  width: widget.size,
                                  height: widget.size,
                                  loop: true,
                                  autoplay: true,
                                  fallbackIcon: InoOrbV2.fallbackIconFor(
                                    widget.state,
                                  ),
                                  fallbackColor: UiColors.of(context).onAccent,
                                ),
                              ],
                            )
                          : CustomPaint(
                              painter: _InoPersonaPainter(
                                personaState: persona,
                                color: activeColor,
                                coreColor: UiColors.of(context).onAccent,
                                phase: _pulse.value,
                                audioLevel: clampedAudio,
                                hovered: _hovered,
                                pressed: _pressed,
                              ),
                            ),
                    ),
                  );
                },
              );
            },
          ),
        ),
      ),
    );
  }
}

final class _InoPersonaPainter extends CustomPainter {
  const _InoPersonaPainter({
    required this.personaState,
    required this.color,
    required this.coreColor,
    required this.phase,
    required this.audioLevel,
    required this.hovered,
    required this.pressed,
  });

  final InoPersonaState personaState;
  final Color color;
  final Color coreColor;
  final double phase;
  final double audioLevel;
  final bool hovered;
  final bool pressed;

  @override
  void paint(Canvas canvas, Size size) {
    final center = Offset(size.width / 2, size.height / 2);
    final radius = size.shortestSide / 2;
    final angle = phase * math.pi * 2;
    final breath = math.sin(angle) * 0.5 + 0.5;

    // 1. Base translucent glass orb gradient
    final basePaint = Paint()
      ..shader = RadialGradient(
        center: const Alignment(-0.28, -0.32),
        radius: 0.92,
        colors: [
          coreColor.withValues(alpha: 0.92),
          color.withValues(alpha: 0.88),
          color.withValues(alpha: 0.42),
          OrbPalette.coreBackdrop.withValues(alpha: 0.94),
        ],
        stops: const [0.0, 0.34, 0.72, 1.0],
      ).createShader(Rect.fromCircle(center: center, radius: radius));
    canvas.drawCircle(center, radius, basePaint);

    // 2. State-specific fluid kinetic layer
    switch (personaState) {
      case InoPersonaState.idle:
        final r = radius * (0.46 + breath * 0.08 + (hovered ? 0.05 : 0.0));
        canvas.drawCircle(
          center,
          r,
          Paint()
            ..color = coreColor.withValues(alpha: 0.22 + breath * 0.12)
            ..style = PaintingStyle.stroke
            ..strokeWidth = math.max(1.2, radius * 0.06),
        );
      case InoPersonaState.listening:
        for (var i = 0; i < 2; i++) {
          final p = (phase + i * 0.5) % 1.0;
          final r = radius * (0.32 + p * (0.58 + audioLevel * 0.14));
          canvas.drawCircle(
            center,
            r,
            Paint()
              ..color = coreColor.withValues(alpha: (1.0 - p) * 0.55)
              ..style = PaintingStyle.stroke
              ..strokeWidth = math.max(1.4, radius * 0.07),
          );
        }
      case InoPersonaState.thinking:
        final arcPaint = Paint()
          ..color = coreColor.withValues(alpha: 0.78)
          ..style = PaintingStyle.stroke
          ..strokeCap = StrokeCap.round
          ..strokeWidth = math.max(1.6, radius * 0.09);
        canvas.drawArc(
          Rect.fromCircle(center: center, radius: radius * 0.56),
          angle,
          math.pi * 0.85,
          false,
          arcPaint,
        );
        canvas.drawArc(
          Rect.fromCircle(center: center, radius: radius * 0.36),
          -angle * 1.4,
          math.pi * 0.65,
          false,
          arcPaint..color = coreColor.withValues(alpha: 0.45),
        );
      case InoPersonaState.speaking:
        final amp = 0.14 + audioLevel * 0.28 + breath * 0.1;
        for (var i = -1; i <= 1; i++) {
          final barH =
              radius * (0.28 + (i == 0 ? amp * 1.3 : amp * 0.85));
          final x = center.dx + i * radius * 0.24;
          canvas.drawLine(
            Offset(x, center.dy - barH / 2),
            Offset(x, center.dy + barH / 2),
            Paint()
              ..color = coreColor.withValues(alpha: 0.88)
              ..strokeCap = StrokeCap.round
              ..strokeWidth = math.max(1.8, radius * 0.1),
          );
        }
      case InoPersonaState.acting:
        final orbitR = radius * 0.52;
        final dotOffset = Offset(
          center.dx + math.cos(angle) * orbitR,
          center.dy + math.sin(angle) * orbitR,
        );
        canvas.drawCircle(
          center,
          orbitR,
          Paint()
            ..color = coreColor.withValues(alpha: 0.28)
            ..style = PaintingStyle.stroke
            ..strokeWidth = math.max(1.2, radius * 0.06),
        );
        canvas.drawCircle(
          dotOffset,
          math.max(2.0, radius * 0.12),
          Paint()..color = coreColor.withValues(alpha: 0.92),
        );
      case InoPersonaState.error:
        final ringR = radius * (0.52 + breath * 0.08);
        canvas.drawCircle(
          center,
          ringR,
          Paint()
            ..color = coreColor.withValues(alpha: 0.72)
            ..style = PaintingStyle.stroke
            ..strokeWidth = math.max(1.6, radius * 0.09),
        );
        canvas.drawCircle(
          center,
          math.max(2.0, radius * 0.13),
          Paint()..color = coreColor.withValues(alpha: 0.92),
        );
    }

    // 3. Subtle specular rim highlight
    canvas.drawCircle(
      center,
      radius - 0.75,
      Paint()
        ..color = coreColor.withValues(alpha: pressed ? 0.42 : 0.22)
        ..style = PaintingStyle.stroke
        ..strokeWidth = 1.2,
    );
  }

  @override
  bool shouldRepaint(_InoPersonaPainter oldDelegate) =>
      oldDelegate.personaState != personaState ||
      oldDelegate.color != color ||
      oldDelegate.phase != phase ||
      oldDelegate.audioLevel != audioLevel ||
      oldDelegate.hovered != hovered ||
      oldDelegate.pressed != pressed;
}

final class _FallbackSphereBackdrop extends StatelessWidget {
  const _FallbackSphereBackdrop({required this.color, required this.state});

  final Color color;
  final PresenceState state;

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

/// Transparent-background flying companion overlay (`smart_watch_widget` style)
/// that smoothly flies [InoOrbV2] to any target [position] with spring physics,
/// supports user drag-to-move, and optionally displays a compact floating HUD
/// pill beside the orb.
final class InoFlyingOrbOverlay extends StatefulWidget {
  const InoFlyingOrbOverlay({
    super.key,
    required this.position,
    this.state = PresenceState.idle,
    this.orbSize = 76,
    this.audioLevel = 0.0,
    this.statusText,
    this.onTap,
    this.onPositionChanged,
  });

  final Offset position;
  final PresenceState state;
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
    final halo = InoOrbV2.haloColorFor(widget.state);
    final label = widget.statusText ?? InoOrbV2.labelFor(widget.state);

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
