import 'dart:async';
import 'dart:math' as math;

import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/media/ic_lottie.dart';
import 'package:intochat_os_flutter_shell/runtime/window/desktop_window_service.dart';

enum CompanionDesktopState {
  idlePresence,
  hoverQuickBar,
  workingHalo,
  fileDropTarget,
  voiceCaption,
}

/// Frameless, per-pixel transparent 60fps Lottie Living Companion supporting
/// all 10 mascots and 5 interactive desktop states (FigCraft UI v5 Page 11).
final class FloatingCompanionScreen extends StatefulWidget {
  const FloatingCompanionScreen({
    super.key,
    this.windowService,
    this.initialMascot = 'ino',
    this.initialMood = 'idle',
    this.initialDesktopState = CompanionDesktopState.idlePresence,
    this.workingProgress = 0.65,
    this.activeToolLabel = '',
    this.voiceCaption = '',
    this.onTap,
  });

  static const List<String> allMascots = [
    'ino',
    'sizzy',
    'yasya',
    'ember',
    'mochi',
    'nyx',
    'pip',
    'bramble',
    'kumo',
    'vex',
  ];

  static String resolveAssetPath(String mascot, [String? _]) =>
      'assets/lottie/mascots/$mascot/$mascot.lottie';

  final DesktopWindowService? windowService;
  final String initialMascot;
  final String initialMood;
  final CompanionDesktopState initialDesktopState;
  final double workingProgress;
  final String activeToolLabel;
  final String voiceCaption;
  final VoidCallback? onTap;

  @override
  State<FloatingCompanionScreen> createState() =>
      _FloatingCompanionScreenState();
}

final class _FloatingCompanionScreenState
    extends State<FloatingCompanionScreen> {
  static const _validMoods = {
    'idle',
    'listening',
    'thinking',
    'speaking',
    'acting',
    'happy',
    'takeoff',
    'land',
    'sleeping',
    'error',
  };

  late final DesktopWindowService _service;
  late String _mascot;
  late String _mood;
  late CompanionDesktopState _desktopState;
  late String _toolLabel;
  late String _caption;
  bool _hovered = false;

  @override
  void initState() {
    super.initState();
    _service = widget.windowService ?? DesktopWindowService();
    _mascot = _normalizeMascot(widget.initialMascot);
    _mood = _normalizeMood(widget.initialMood);
    _desktopState = widget.initialDesktopState;
    _toolLabel = widget.activeToolLabel;
    _caption = widget.voiceCaption;
    _service.listenCompanionState((persona, state, toolLabel) {
      if (!mounted) return;
      final normMood = _normalizeMood(state);
      setState(() {
        _mascot = _normalizeMascot(persona);
        _mood = normMood;
        _toolLabel = toolLabel;
        if (normMood == 'acting' || normMood == 'thinking') {
          _desktopState = CompanionDesktopState.workingHalo;
        } else if (normMood == 'listening' || normMood == 'speaking') {
          _desktopState = CompanionDesktopState.voiceCaption;
          if (toolLabel.isNotEmpty) _caption = toolLabel;
        } else {
          _desktopState = CompanionDesktopState.idlePresence;
        }
      });
    });
  }

  String _normalizeMascot(String raw) {
    final norm = raw.trim().toLowerCase();
    return FloatingCompanionScreen.allMascots.contains(norm) ? norm : 'ino';
  }

  String _normalizeMood(String raw) {
    final norm = raw.trim().toLowerCase();
    return _validMoods.contains(norm) ? norm : 'idle';
  }

  String get _displayName => _mascot[0].toUpperCase() + _mascot.substring(1);

  String get _moodLabel => switch (_mood) {
    'thinking' => 'Thinking…',
    'speaking' => 'Speaking',
    'listening' => 'Listening',
    'acting' => 'Working',
    'happy' => 'Done',
    'takeoff' => 'On your desktop',
    'land' => 'Returning…',
    'sleeping' => 'Sleeping',
    'error' => 'Needs you',
    _ => 'Ready',
  };

  void _cycleMascot() {
    const roster = FloatingCompanionScreen.allMascots;
    final idx = roster.indexOf(_mascot);
    final next = roster[(idx + 1) % roster.length];
    setState(() => _mascot = next);
    unawaited(_service.sendHostCommand('switchMascot:$next'));
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final assetPath = FloatingCompanionScreen.resolveAssetPath(_mascot);
    final effectiveState = _hovered
        ? CompanionDesktopState.hoverQuickBar
        : _desktopState;

    Widget mascotBody = IcLottie(
      asset: assetPath,
      markerName: _mood,
      adaptThemeColors: true,
      width: 92,
      height: 92,
      loop: _mood != 'happy' && _mood != 'takeoff' && _mood != 'land',
      semanticsLabel: '$_displayName — $_moodLabel',
    );

    if (effectiveState == CompanionDesktopState.workingHalo) {
      mascotBody = CustomPaint(
        painter: _WorkingHaloPainter(
          progress: widget.workingProgress,
          color: t.colors.accent,
          trackColor: t.colors.borderStrong,
        ),
        child: Padding(padding: const EdgeInsets.all(6), child: mascotBody),
      );
    } else if (effectiveState == CompanionDesktopState.fileDropTarget) {
      mascotBody = Container(
        padding: const EdgeInsets.all(4),
        decoration: BoxDecoration(
          borderRadius: BorderRadius.circular(t.radii.panel),
          border: Border.all(color: t.colors.accent, width: 2),
          color: t.colors.accent.withValues(alpha: 0.12),
        ),
        child: mascotBody,
      );
    }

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
                      widget.onTap ??
                      () => unawaited(_service.focusMainWindow()),
                  builder: (_, state, _) => AnimatedScale(
                    scale: state.isPressed ? 0.94 : (_hovered ? 1.05 : 1.0),
                    duration: t.motion.micro,
                    child: mascotBody,
                  ),
                ),
                AnimatedOpacity(
                  opacity: (_mood == 'takeoff' || _mood == 'land') ? 0.0 : 1.0,
                  duration: t.motion.micro,
                  child: _buildStatusPill(t, effectiveState),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }

  Widget _buildStatusPill(IcThemeData t, CompanionDesktopState state) {
    final pillText = switch (state) {
      CompanionDesktopState.workingHalo =>
        _toolLabel.isNotEmpty
            ? _toolLabel
            : '${(widget.workingProgress * 100).round()}%',
      CompanionDesktopState.fileDropTarget => 'Drop › Open or Ask',
      CompanionDesktopState.voiceCaption =>
        _caption.isNotEmpty ? '"$_caption"' : 'Listening…',
      CompanionDesktopState.hoverQuickBar ||
      CompanionDesktopState.idlePresence => '$_displayName · $_moodLabel',
    };

    final (statusColor, statusIcon) = switch (_mood) {
      'listening' || 'speaking' => (t.colors.accent, 'microphone'),
      'thinking' || 'acting' => (t.colors.thinking, 'circle-notch'),
      'error' => (t.colors.fault, 'warning'),
      _ => (t.colors.done, 'check'),
    };

    return Container(
      constraints: const BoxConstraints(maxWidth: 152),
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
      decoration: BoxDecoration(
        color: t.colors.vellumPill,
        borderRadius: BorderRadius.circular(t.radii.pill),
        border: Border.all(color: t.colors.borderSpecular),
        boxShadow: t.elevation.md,
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        spacing: 5,
        children: [
          IcIcon(name: statusIcon, size: 11, color: statusColor),
          Flexible(
            child: Text(
              pillText,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: t.type.caption.copyWith(color: t.colors.ink),
            ),
          ),
          NakedButton(
            semanticLabel: 'companion:switch-mascot',
            onPressed: _cycleMascot,
            builder: (_, _, _) =>
                IcIcon(name: 'sparkles', size: 12, color: t.colors.accent),
          ),
        ],
      ),
    );
  }
}

final class _WorkingHaloPainter extends CustomPainter {
  const _WorkingHaloPainter({
    required this.progress,
    required this.color,
    required this.trackColor,
  });

  final double progress;
  final Color color, trackColor;

  @override
  void paint(Canvas canvas, Size size) {
    final center = Offset(size.width / 2, size.height / 2);
    final radius = math.min(size.width, size.height) / 2 - 2;
    final trackPaint = Paint()
      ..color = trackColor
      ..style = PaintingStyle.stroke
      ..strokeWidth = 3;
    final arcPaint = Paint()
      ..color = color
      ..style = PaintingStyle.stroke
      ..strokeWidth = 3
      ..strokeCap = StrokeCap.round;
    canvas.drawCircle(center, radius, trackPaint);
    canvas.drawArc(
      Rect.fromCircle(center: center, radius: radius),
      -math.pi / 2,
      2 * math.pi * progress.clamp(0.0, 1.0),
      false,
      arcPaint,
    );
  }

  @override
  bool shouldRepaint(_WorkingHaloPainter old) =>
      old.progress != progress || old.color != color;
}
