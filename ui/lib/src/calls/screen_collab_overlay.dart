import 'dart:async';
import 'dart:math' as math;

import 'package:flutter/gestures.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:livekit_client/livekit_client.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../primitives/primitives.dart';
import '../theme/colors/ui_colors.dart';
import '../theme/mix/ui_theme.dart';
import '../theme/tokens/ui_shadows.dart';
import '../theme/tokens/ui_tokens.dart';
import 'livekit_call_controller.dart';
part 'screen_collab_overlay_canvas.dart';
part 'screen_collab_overlay_widgets.dart';

class ScreenCollabStage extends StatefulWidget {
  const ScreenCollabStage({
    super.key,
    required this.controller,
    required this.sharer,
    required this.track,
  });

  final LiveKitCallController controller;
  final Participant sharer;
  final VideoTrack track;

  @override
  State<ScreenCollabStage> createState() => _ScreenCollabStageState();
}

class _ScreenCollabStageState extends State<ScreenCollabStage> {
  final FocusNode _focusNode = FocusNode();
  Timer? _fadeTimer;

  @override
  void initState() {
    super.initState();
    _fadeTimer = Timer.periodic(const Duration(milliseconds: 250), (_) {
      if (mounted &&
          (widget.controller.collabPings.isNotEmpty ||
              widget.controller.collabCursors.isNotEmpty)) {
        setState(() {});
      }
    });
  }

  @override
  void dispose() {
    _fadeTimer?.cancel();
    _focusNode.dispose();
    super.dispose();
  }

  int? _mapLogicalKeyToWin32Vk(LogicalKeyboardKey key) {
    final id = key.keyId;
    if (id >= 0x61 && id <= 0x7A) return id - 0x20;
    if (id >= 0x30 && id <= 0x39) return id;
    if (key == LogicalKeyboardKey.space) return 0x20;
    if (key == LogicalKeyboardKey.enter ||
        key == LogicalKeyboardKey.numpadEnter) {
      return 0x0D;
    }
    if (key == LogicalKeyboardKey.backspace) return 0x08;
    if (key == LogicalKeyboardKey.tab) return 0x09;
    if (key == LogicalKeyboardKey.escape) return 0x1B;
    if (key == LogicalKeyboardKey.delete) return 0x2E;
    if (key == LogicalKeyboardKey.arrowLeft) return 0x25;
    if (key == LogicalKeyboardKey.arrowUp) return 0x26;
    if (key == LogicalKeyboardKey.arrowRight) return 0x27;
    if (key == LogicalKeyboardKey.arrowDown) return 0x28;
    if (key == LogicalKeyboardKey.home) return 0x24;
    if (key == LogicalKeyboardKey.end) return 0x23;
    if (key == LogicalKeyboardKey.pageUp) return 0x21;
    if (key == LogicalKeyboardKey.pageDown) return 0x22;
    if (key == LogicalKeyboardKey.shiftLeft ||
        key == LogicalKeyboardKey.shiftRight) {
      return 0x10;
    }
    if (key == LogicalKeyboardKey.controlLeft ||
        key == LogicalKeyboardKey.controlRight) {
      return 0x11;
    }
    if (key == LogicalKeyboardKey.altLeft ||
        key == LogicalKeyboardKey.altRight) {
      return 0x12;
    }
    if (key == LogicalKeyboardKey.mediaPlayPause) return 0xB3;
    if (key == LogicalKeyboardKey.audioVolumeMute) return 0xAD;
    if (key == LogicalKeyboardKey.audioVolumeDown) return 0xAE;
    if (key == LogicalKeyboardKey.audioVolumeUp) return 0xAF;
    return null;
  }

  void _rebuild(VoidCallback fn) => setState(fn);

  @override
  Widget build(BuildContext context) => _buildStage(context);
}
