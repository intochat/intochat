import 'dart:async';

import 'package:flutter/material.dart';

import 'call_api.dart';
import 'call_stage_view.dart';
import 'livekit_call_controller.dart';

export 'call_stage_view.dart' show CallStageView, isParticipantAudioMuted;

/// Backwards-compatible LiveKit call stage wrapper delegating directly to the
/// unified [CallStageView] (`DESIGN.md §13.5`).
///
/// Strictly tokenized onto Warm Ink & Paper (`UiColors` / `UiType` / `UiRadius`):
/// zero raw hex literals, zero raw Material palette colors, zero colour status dots,
/// zero italics, and all errors sanitized through [FriendlyErrorFormatter] into
/// bounded [FriendlyErrorBanner].
class VideoCallView extends StatefulWidget {
  const VideoCallView({
    super.key,
    required this.api,
    required this.conversationId,
    required this.callTitle,
    this.roomId,
    this.includeIno = false,
    this.initialVideoEnabled = true,
    this.displayName,
    this.onClose,
    this.onMinimize,
    this.controller,
  });

  final CallApi api;
  final String conversationId;
  final String callTitle;
  final String? roomId;
  final bool includeIno;
  final bool initialVideoEnabled;
  final String? displayName;
  final VoidCallback? onClose;
  final VoidCallback? onMinimize;
  final LiveKitCallController? controller;

  @override
  State<VideoCallView> createState() => _VideoCallViewState();
}

class _VideoCallViewState extends State<VideoCallView> {
  late final LiveKitCallController _controller;
  late final bool _ownsController;

  @override
  void initState() {
    super.initState();
    _ownsController = widget.controller == null;
    _controller =
        widget.controller ??
        LiveKitCallController(
          api: widget.api,
          conversationId: widget.conversationId,
          callTitle: widget.callTitle,
          initialVideoEnabled: widget.initialVideoEnabled,
          displayName: widget.displayName,
        );
    if (_ownsController) {
      unawaited(
        _controller.connect(
          roomId: widget.roomId,
          includeIno: widget.includeIno,
        ),
      );
    }
  }

  @override
  void dispose() {
    if (_ownsController) {
      _controller.dispose();
    }
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return CallStageView(
      session: _controller,
      api: widget.api,
      callTitle: widget.callTitle,
      includeIno: widget.includeIno,
      onClose: widget.onClose,
      onMinimize: widget.onMinimize,
    );
  }
}
