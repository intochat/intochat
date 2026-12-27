import 'dart:async';

import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../core/design/ic_icon.dart';
import '../../core/design/ic_theme.dart';
import '../../core/kit/ic_lottie.dart';
import '../../core/window/desktop_window_service.dart';

/// Frameless, per-pixel transparent 8-state 60fps Lottie Living Companion
/// (`Ino`, `Sizzy`, `Yasya` — rigged in FigCraft, animated in EffectCraft).
final class FloatingCompanionScreen extends StatefulWidget {
  const FloatingCompanionScreen({
    super.key,
    this.windowService,
    this.initialMascot = 'ino',
    this.initialMood = 'idle',
    this.onTap,
  });

  final DesktopWindowService? windowService;
  final String initialMascot;
  final String initialMood;
  final VoidCallback? onTap;

  @override
  State<FloatingCompanionScreen> createState() =>
      _FloatingCompanionScreenState();
}

final class _FloatingCompanionScreenState
    extends State<FloatingCompanionScreen> {
  static const _validMascots = ['ino', 'sizzy', 'yasya'];
  static const _validMoods = {
    'idle',
    'listening',
    'thinking',
    'speaking',
    'acting',
    'happy',
    'sleeping',
    'error',
  };

  late final DesktopWindowService _service;
  late String _mascot;
  late String _mood;
  bool _hovered = false;

  @override
  void initState() {
    super.initState();
    _service = widget.windowService ?? DesktopWindowService();
    _mascot = _normalizeMascot(widget.initialMascot);
    _mood = _normalizeMood(widget.initialMood);
    _service.listenCompanionState((persona, state, _) {
      if (!mounted) return;
      setState(() {
        _mascot = _normalizeMascot(persona);
        _mood = _normalizeMood(state);
      });
    });
  }

  String _normalizeMascot(String raw) {
    final norm = raw.trim().toLowerCase();
    return _validMascots.contains(norm) ? norm : 'ino';
  }

  String _normalizeMood(String raw) {
    final norm = raw.trim().toLowerCase();
    return _validMoods.contains(norm) ? norm : 'idle';
  }

  String get _displayName =>
      _mascot[0].toUpperCase() + _mascot.substring(1);

  String get _moodLabel => switch (_mood) {
    'thinking' => 'Thinking…',
    'speaking' => 'Speaking',
    'listening' => 'Listening',
    'acting' => 'Working',
    'happy' => 'Done',
    'sleeping' => 'Sleeping',
    'error' => 'Needs you',
    _ => 'Ready',
  };

  void _cycleMascot() {
    final idx = _validMascots.indexOf(_mascot);
    final next = _validMascots[(idx + 1) % _validMascots.length];
    setState(() => _mascot = next);
    unawaited(_service.sendHostCommand('switchMascot:$next'));
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final assetPath =
        'assets/lottie/mascots/$_mascot/${_mascot}_$_mood.json';

    return ColoredBox(
      color: const Color(0x00000000),
      child: Center(
        child: MouseRegion(
          onEnter: (_) => setState(() => _hovered = true),
          onExit: (_) => setState(() => _hovered = false),
          child: GestureDetector(
            onPanStart: (_) => unawaited(_service.startOrbDrag()),
            onSecondaryTap: _cycleMascot,
            child: Column(
              mainAxisSize: MainAxisSize.min,
              spacing: 4,
              children: [
                NakedButton(
                  onPressed:
                      widget.onTap ?? () => unawaited(_service.focusMainWindow()),
                  builder: (_, state, _) => AnimatedScale(
                    scale: state.isPressed
                        ? 0.94
                        : (_hovered ? 1.06 : 1.0),
                    duration: t.motion.micro,
                    child: IcLottie(
                      asset: assetPath,
                      width: 96,
                      height: 96,
                      loop: _mood != 'happy',
                      semanticsLabel: '$_displayName — $_moodLabel',
                    ),
                  ),
                ),
                AnimatedOpacity(
                  opacity: _hovered ? 1.0 : 0.0,
                  duration: t.motion.micro,
                  child: Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 10,
                      vertical: 4,
                    ),
                    decoration: BoxDecoration(
                      color: t.colors.surface.withValues(alpha: 0.92),
                      borderRadius: BorderRadius.circular(999),
                      border: Border.all(color: t.colors.borderStrong),
                    ),
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      spacing: 6,
                      children: [
                        Text(
                          '$_displayName · $_moodLabel',
                          style: t.type.caption.copyWith(color: t.colors.ink),
                        ),
                        NakedButton(
                          onPressed: _cycleMascot,
                          builder: (_, _, _) => IcIcon(
                            name: 'sparkles',
                            size: 12,
                            color: t.colors.accent,
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
