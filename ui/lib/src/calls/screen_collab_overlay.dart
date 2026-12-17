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

/// Full-bleed screen/window share stage with live Collaboration Mode (cursors +
/// laser pings) and consent-gated Remote Control (normalized
/// mouse/scroll/keyboard over LiveKit DataChannel).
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
    // Periodically repaint to fade out collab pings and stale cursors.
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
    // ASCII letters a-z -> 0x41..0x5A
    if (id >= 0x61 && id <= 0x7A) return id - 0x20;
    // Digits 0-9 -> 0x30..0x39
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

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final ctrl = widget.controller;
    final isLocalSharer = widget.sharer is LocalParticipant;
    final sharerName = widget.sharer.name.isNotEmpty
        ? widget.sharer.name
        : (isLocalSharer ? 'Your screen' : widget.sharer.identity);

    return Focus(
      focusNode: _focusNode,
      autofocus: ctrl.isRemoteControlling,
      onKeyEvent: (node, event) {
        // Emergency kill switch: Escape immediately revokes remote control or cancels Ino action.
        if (event is KeyDownEvent &&
            event.logicalKey == LogicalKeyboardKey.escape) {
          if (ctrl.pendingInoAction != null) {
            unawaited(ctrl.respondToInoAction(false));
            return KeyEventResult.handled;
          }
          if (ctrl.remoteControlGrantedTo != null || ctrl.isRemoteControlling) {
            unawaited(ctrl.revokeRemoteControl());
            return KeyEventResult.handled;
          }
        }
        if (!ctrl.isRemoteControlling) return KeyEventResult.ignored;
        final vk = _mapLogicalKeyToWin32Vk(event.logicalKey);
        if (vk == null) return KeyEventResult.ignored;
        if (event is KeyDownEvent) {
          ctrl.sendRemoteKeyEvent(vk, true);
          return KeyEventResult.handled;
        } else if (event is KeyUpEvent) {
          ctrl.sendRemoteKeyEvent(vk, false);
          return KeyEventResult.handled;
        }
        return KeyEventResult.ignored;
      },
      child: ClipRRect(
        borderRadius: BorderRadius.circular(tokens.card),
        child: Container(
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(tokens.card),
            border: Border.all(color: c.borderHairline),
          ),
          child: Column(
            children: [
              // Top toolbar: Sharer badge, Audio badge, Collaboration toggle, Remote Control controls
              Container(
                padding: const EdgeInsets.symmetric(
                  horizontal: 14,
                  vertical: 8,
                ),
                decoration: BoxDecoration(
                  color: c.surfaceCard,
                  border: Border(bottom: BorderSide(color: c.borderHairline)),
                ),
                child: Wrap(
                  spacing: 8,
                  runSpacing: 6,
                  crossAxisAlignment: WrapCrossAlignment.center,
                  alignment: WrapAlignment.spaceBetween,
                  children: [
                    Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Icon(LucideIcons.monitorUp, size: 15, color: c.accent),
                        const SizedBox(width: 8),
                        ConstrainedBox(
                          constraints: const BoxConstraints(maxWidth: 260),
                          child: Text(
                            isLocalSharer
                                ? 'Sharing: ${ctrl.screenShareSourceName ?? "Screen"}'
                                : '$sharerName is sharing',
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: UiType.textStyle(
                              12.5,
                              color: c.textStrong,
                              weight: FontWeight.w600,
                            ),
                          ),
                        ),
                        if (isLocalSharer &&
                            ctrl.isScreenShareAudioEnabled) ...[
                          const SizedBox(width: 8),
                          _Badge(
                            icon: LucideIcons.volume2,
                            label: ctrl.isScreenShareMediaMode
                                ? 'Audio · 60fps Film'
                                : 'Audio Shared',
                            color: c.accent,
                          ),
                        ],
                      ],
                    ),
                    Wrap(
                      spacing: 8,
                      runSpacing: 6,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      children: [
                        _ToolbarButton(
                          icon: LucideIcons.mousePointer2,
                          label: ctrl.isCollaborationEnabled
                              ? 'Collaborating'
                              : 'Collaborate',
                          active: ctrl.isCollaborationEnabled,
                          onTap: ctrl.toggleCollaboration,
                        ),
                        if (!isLocalSharer) ...[
                          if (ctrl.isRemoteControlling)
                            _ToolbarButton(
                              icon: LucideIcons.hand,
                              label: 'Release Control (Esc)',
                              danger: true,
                              onTap: () =>
                                  unawaited(ctrl.revokeRemoteControl()),
                            )
                          else if (ctrl.isRemoteControlRequestedByMe)
                            _Badge(
                              icon: LucideIcons.clock,
                              label: 'Waiting for approval…',
                              color: c.textMuted,
                            )
                          else
                            _ToolbarButton(
                              icon: LucideIcons.gamepad2,
                              label: 'Request Control',
                              onTap: () =>
                                  unawaited(ctrl.requestRemoteControl()),
                            ),
                        ] else ...[
                          if (ctrl.remoteControlGrantedTo != null)
                            _ToolbarButton(
                              icon: LucideIcons.shieldOff,
                              label: 'Stop Remote Control (Esc)',
                              danger: true,
                              onTap: () =>
                                  unawaited(ctrl.revokeRemoteControl()),
                            ),
                          _ToolbarButton(
                            icon: LucideIcons.monitorOff,
                            label: 'Stop Sharing',
                            danger: true,
                            onTap: () => unawaited(ctrl.stopScreenShare()),
                          ),
                        ],
                      ],
                    ),
                  ],
                ),
              ),
              // Consent banner on sharer side when a viewer requests remote control
              if (isLocalSharer && ctrl.remoteControlRequestFrom != null)
                Container(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 14,
                    vertical: 8,
                  ),
                  decoration: BoxDecoration(
                    color: c.accentTint,
                    border: Border(
                      bottom: BorderSide(
                        color: c.accent.withValues(alpha: 0.35),
                      ),
                    ),
                  ),
                  child: Row(
                    children: [
                      Icon(LucideIcons.gamepad2, size: 16, color: c.accent),
                      const SizedBox(width: 8),
                      Expanded(
                        child: Text(
                          '${ctrl.remoteControlRequestName ?? "Participant"} is requesting remote control of your mouse & keyboard.',
                          style: UiType.textStyle(
                            12.5,
                            color: c.textStrong,
                            weight: FontWeight.w500,
                          ),
                        ),
                      ),
                      const SizedBox(width: 8),
                      UiMixButton.preset(
                        label: 'Deny',
                        style: UiMixButtonStyle.secondary,
                        compact: true,
                        onPressed: () => unawaited(ctrl.denyRemoteControl()),
                      ),
                      const SizedBox(width: 6),
                      UiMixButton.preset(
                        label: 'Allow Control',
                        style: UiMixButtonStyle.primary,
                        compact: true,
                        onPressed: () => unawaited(ctrl.approveRemoteControl()),
                      ),
                    ],
                  ),
                ),
              // Interactive video surface with collab cursors, laser pings & remote control capture
              Expanded(
                child: LayoutBuilder(
                  builder: (context, constraints) {
                    final size = Size(
                      constraints.maxWidth,
                      constraints.maxHeight,
                    );
                    Offset normalize(Offset localPos) {
                      final nx = size.width > 0
                          ? (localPos.dx / size.width).clamp(0.0, 1.0)
                          : 0.0;
                      final ny = size.height > 0
                          ? (localPos.dy / size.height).clamp(0.0, 1.0)
                          : 0.0;
                      return Offset(nx, ny);
                    }

                    String buttonName(int buttons) {
                      if ((buttons & kSecondaryMouseButton) != 0) {
                        return 'right';
                      }
                      if ((buttons & kMiddleMouseButton) != 0) return 'middle';
                      return 'left';
                    }

                    return MouseRegion(
                      cursor: ctrl.isRemoteControlling
                          ? SystemMouseCursors.precise
                          : (ctrl.isCollaborationEnabled
                                ? SystemMouseCursors.click
                                : SystemMouseCursors.basic),
                      onHover: (event) {
                        final n = normalize(event.localPosition);
                        if (ctrl.isCollaborationEnabled) {
                          ctrl.sendCollabCursor(n.dx, n.dy);
                        }
                        if (ctrl.isRemoteControlling) {
                          ctrl.sendRemoteMouseMove(n.dx, n.dy);
                        }
                      },
                      child: Listener(
                        behavior: HitTestBehavior.opaque,
                        onPointerDown: (event) {
                          _focusNode.requestFocus();
                          final n = normalize(event.localPosition);
                          if (ctrl.isCollaborationEnabled &&
                              !ctrl.isRemoteControlling) {
                            ctrl.sendCollabPing(n.dx, n.dy);
                          }
                          if (ctrl.isRemoteControlling) {
                            ctrl.sendRemoteMouseMove(n.dx, n.dy);
                            ctrl.sendRemoteMouseButton(
                              buttonName(event.buttons),
                              true,
                            );
                          }
                        },
                        onPointerMove: (event) {
                          final n = normalize(event.localPosition);
                          if (ctrl.isCollaborationEnabled) {
                            ctrl.sendCollabCursor(n.dx, n.dy);
                          }
                          if (ctrl.isRemoteControlling) {
                            ctrl.sendRemoteMouseMove(n.dx, n.dy);
                          }
                        },
                        onPointerUp: (event) {
                          if (ctrl.isRemoteControlling) {
                            ctrl.sendRemoteMouseButton('left', false);
                          }
                        },
                        onPointerSignal: (event) {
                          if (ctrl.isRemoteControlling &&
                              event is PointerScrollEvent) {
                            ctrl.sendRemoteMouseWheel(
                              event.scrollDelta.dx / 100.0,
                              event.scrollDelta.dy / 100.0,
                            );
                          }
                        },
                        child: Stack(
                          fit: StackFit.expand,
                          children: [
                            Container(
                              color: c.surfaceInk,
                              child: VideoTrackRenderer(
                                widget.track,
                                fit: VideoViewFit.contain,
                              ),
                            ),
                            // Live collaborative cursors
                            for (final cursor in ctrl.collabCursors)
                              Positioned(
                                left: cursor.nx * size.width,
                                top: cursor.ny * size.height,
                                child: IgnorePointer(
                                  child: _RemoteCursorBadge(
                                    name: cursor.displayName,
                                    color: c.accent,
                                  ),
                                ),
                              ),
                            // Ephemeral laser / click pings
                            for (final ping in ctrl.collabPings)
                              Positioned(
                                left: ping.nx * size.width - 18,
                                top: ping.ny * size.height - 18,
                                child: IgnorePointer(
                                  child: _LaserPing(
                                    createdAt: ping.createdAt,
                                    color: c.accent,
                                  ),
                                ),
                              ),
                            // Ino visual action approval ring (Skydive mode)
                            if (ctrl.pendingInoAction case final action?)
                              Positioned(
                                left: (action.nx * size.width - 24).clamp(
                                  8.0,
                                  math.max(8.0, size.width - 260),
                                ),
                                top: (action.ny * size.height - 24).clamp(
                                  8.0,
                                  math.max(8.0, size.height - 96),
                                ),
                                child: _InoApprovalCard(
                                  label: action.label,
                                  onApprove: () =>
                                      unawaited(ctrl.respondToInoAction(true)),
                                  onCancel: () =>
                                      unawaited(ctrl.respondToInoAction(false)),
                                ),
                              ),
                          ],
                        ),
                      ),
                    );
                  },
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

class _InoApprovalCard extends StatelessWidget {
  const _InoApprovalCard({
    required this.label,
    required this.onApprove,
    required this.onCancel,
  });

  final String label;
  final VoidCallback onApprove;
  final VoidCallback onCancel;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Material(
      color: UiColors.transparent,
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Container(
            width: 36,
            height: 36,
            decoration: BoxDecoration(
              shape: BoxShape.circle,
              border: Border.all(color: c.accent, width: 3),
              color: c.accent.withValues(alpha: 0.25),
            ),
            child: Icon(LucideIcons.sparkles, size: 16, color: c.accent),
          ),
          const SizedBox(width: 8),
          Container(
            padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
            decoration: BoxDecoration(
              color: c.surfaceCard,
              borderRadius: BorderRadius.circular(tokens.button),
              border: Border.all(color: c.accent, width: 1.5),
              boxShadow: UiShadows.lg(c),
            ),
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                ConstrainedBox(
                  constraints: const BoxConstraints(maxWidth: 160),
                  child: Text(
                    label,
                    maxLines: 2,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      12,
                      color: c.textStrong,
                      weight: FontWeight.w600,
                    ),
                  ),
                ),
                const SizedBox(width: 8),
                UiMixButton.preset(
                  label: 'Cancel',
                  style: UiMixButtonStyle.secondary,
                  compact: true,
                  onPressed: onCancel,
                ),
                const SizedBox(width: 4),
                UiMixButton.preset(
                  label: 'Allow',
                  style: UiMixButtonStyle.primary,
                  compact: true,
                  onPressed: onApprove,
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }
}

class _RemoteCursorBadge extends StatelessWidget {
  const _RemoteCursorBadge({required this.name, required this.color});

  final String name;
  final Color color;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        Icon(LucideIcons.mousePointer2, size: 16, color: color),
        const SizedBox(width: 2),
        Container(
          padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 2),
          decoration: BoxDecoration(
            color: color,
            borderRadius: BorderRadius.circular(UiRadius.xs),
          ),
          child: Text(
            name,
            style: UiType.textStyle(
              11.5,
              color: c.onAccent,
              weight: FontWeight.w600,
            ),
          ),
        ),
      ],
    );
  }
}

class _LaserPing extends StatelessWidget {
  const _LaserPing({required this.createdAt, required this.color});

  final DateTime createdAt;
  final Color color;

  @override
  Widget build(BuildContext context) {
    final ageMs = DateTime.now().difference(createdAt).inMilliseconds;
    final t = (ageMs / 2200.0).clamp(0.0, 1.0);
    final opacity = (1.0 - t).clamp(0.0, 1.0);
    return Opacity(
      opacity: opacity,
      child: Container(
        width: 36,
        height: 36,
        decoration: BoxDecoration(
          shape: BoxShape.circle,
          border: Border.all(color: color, width: 2.5),
          color: color.withValues(alpha: 0.22),
        ),
      ),
    );
  }
}

class _Badge extends StatelessWidget {
  const _Badge({required this.icon, required this.label, required this.color});

  final IconData icon;
  final String label;
  final Color color;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
      decoration: BoxDecoration(
        color: color.withValues(alpha: 0.14),
        borderRadius: BorderRadius.circular(UiRadius.xs),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(icon, size: 12, color: color),
          const SizedBox(width: 4),
          Text(
            label,
            style: UiType.textStyle(
              11.5,
              color: color,
              weight: FontWeight.w600,
            ),
          ),
        ],
      ),
    );
  }
}

class _ToolbarButton extends StatelessWidget {
  const _ToolbarButton({
    required this.icon,
    required this.label,
    required this.onTap,
    this.active = false,
    this.danger = false,
  });

  final IconData icon;
  final String label;
  final VoidCallback onTap;
  final bool active;
  final bool danger;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final fg = danger ? c.error : (active ? c.accent : c.textStrong);
    final bg = danger ? c.errorBg : (active ? c.accentTint : c.surfaceSunk);
    return InkWell(
      borderRadius: BorderRadius.circular(UiRadius.sm),
      onTap: onTap,
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
        decoration: BoxDecoration(
          color: bg,
          borderRadius: BorderRadius.circular(UiRadius.sm),
          border: Border.all(
            color: danger ? c.error : (active ? c.accent : c.borderHairline),
          ),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(icon, size: 13.5, color: fg),
            const SizedBox(width: 6),
            Text(
              label,
              style: UiType.textStyle(12, color: fg, weight: FontWeight.w600),
            ),
          ],
        ),
      ),
    );
  }
}
