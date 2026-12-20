part of 'screen_collab_overlay.dart';

extension _ScreenCollabStageCanvas on _ScreenCollabStageState {
  Widget _buildStage(BuildContext context) {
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
                                ? 'Audio Ã‚Â· 60fps Film'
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
                              label: 'Waiting for approvalÃ¢â‚¬Â¦',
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
