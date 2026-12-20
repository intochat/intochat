part of 'whole_brain_scene.dart';

extension _WholeBrainSceneBuild on WholeBrainSceneState {
  Widget _buildScene(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final palette = BrainVizPalette.fromColors(c);
    final effectiveShader = widget.shaderMode ?? c.preset.defaultShaderMode;

    final canvasLayer = MouseRegion(
      onHover: widget.interactive ? (e) => _handleHover(e.localPosition) : null,
      onExit: (_) {
        if (_hoveredId != null) _rebuild(() => _hoveredId = null);
      },
      cursor: _hoveredId != null
          ? SystemMouseCursors.click
          : (widget.interactive ? SystemMouseCursors.grab : MouseCursor.defer),
      child: Listener(
        onPointerSignal: widget.interactive
            ? (event) {
                if (event is PointerScrollEvent && event.scrollDelta.dy != 0) {
                  _camera.zoomBy(event.scrollDelta.dy < 0 ? 1.12 : 0.89);
                }
              }
            : null,
        child: GestureDetector(
          behavior: HitTestBehavior.opaque,
          onTapUp: _handleTapUp,
          onScaleStart: widget.interactive
              ? (details) {
                  _lastFocalPoint = details.localFocalPoint;
                  _zoomAtScaleStart = _camera.zoom;
                }
              : null,
          onScaleUpdate: widget.interactive
              ? (details) {
                  final delta =
                      details.localFocalPoint -
                      (_lastFocalPoint ?? details.localFocalPoint);
                  _lastFocalPoint = details.localFocalPoint;

                  if ((details.scale - 1.0).abs() > 0.01) {
                    _camera.setZoom(_zoomAtScaleStart * details.scale);
                  }
                  final shiftDown = HardwareKeyboard.instance.isShiftPressed;
                  if (shiftDown) {
                    _camera.panBy(delta);
                  } else {
                    _camera.orbit(
                      deltaYaw: delta.dx * 0.0085,
                      deltaPitch: delta.dy * 0.0075,
                    );
                  }
                }
              : null,
          child: WholeBrainRenderBox(
            controller: _camera,
            engine: _renderEngine,
            palette: palette,
            shaderMode: effectiveShader,
            nodes: _nodes,
            edges: _edges,
            positions: _layoutEngine.positions,
            idToIndex: _layoutEngine.idToIndex,
            pulsePool: _pulsePool,
            compact: widget.compact,
            selectedElementId: _selectedId,
            hoveredElementId: _hoveredId,
            highlightedTraceId: _highlightedTraceId,
          ),
        ),
      ),
    );

    final body = LayoutBuilder(
      builder: (context, constraints) {
        final narrowInspector =
            constraints.hasBoundedWidth && constraints.maxWidth < 720;
        final inspectorOpen =
            _inspection != null && _effectiveShowInspector && !widget.compact;
        return Stack(
          fit: StackFit.expand,
          children: [
            canvasLayer,
            if (_effectiveShowHud && !widget.compact)
              Positioned(
                left: 16,
                right: inspectorOpen && !narrowInspector ? 404 : 16,
                top: 14,
                child: IgnorePointer(
                  child: Wrap(
                    spacing: 8,
                    runSpacing: 6,
                    crossAxisAlignment: WrapCrossAlignment.center,
                    children: [
                      Container(
                        padding: const EdgeInsets.symmetric(
                          horizontal: 8,
                          vertical: 4,
                        ),
                        decoration: BoxDecoration(
                          color: c.surfaceCard.withValues(alpha: 0.9),
                          borderRadius: BorderRadius.circular(tokens.pill),
                          border: Border.all(color: c.borderHairline),
                        ),
                        child: Row(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            UiLottie(
                              asset: 'assets/lottie/brain_resonance.json',
                              width: 16,
                              height: 16,
                              fallbackIcon: 'orbit',
                              fallbackColor: c.accent,
                            ),
                            const SizedBox(width: 6),
                            ValueListenableBuilder<BrainSemanticZoomTier>(
                              valueListenable: _zoomTier,
                              builder: (_, lod, _) => Text(
                                lod.label.toUpperCase(),
                                style: UiType.tabularStyle(
                                  11.5,
                                  weight: FontWeight.w700,
                                  color: c.accent,
                                ),
                              ),
                            ),
                          ],
                        ),
                      ),
                      TagPill(
                        label:
                            '${_nodes.length} NODES · ${_edges.length} EDGES · ${_pulsePool.activeCount} PULSES',
                        tone: TagTone.neutral,
                      ),
                      if (_nodeById['res:gi:scorecard'] case final giNode?
                          when giNode.subtitle.isNotEmpty)
                        TagPill(
                          key: const ValueKey('whole-brain-gi-scorecard-pill'),
                          label: 'GI · ${giNode.subtitle.toUpperCase()}',
                          tone: TagTone.done,
                          icon: LucideIcons.sparkles,
                        ),
                      if (_observatory case final obs?) ...[
                        TagPill(
                          key: const ValueKey('observatory-hud-scorecard'),
                          label:
                              'S1 ${obs.system1OffloadPercent.toStringAsFixed(0)}% · D_B ${obs.fractalDimension.toStringAsFixed(2)} · ${obs.promotedRuleCount} RULES · ${obs.knotCount} KNOTS',
                          tone: obs.promotedRuleCount > 0 || obs.knotCount > 0
                              ? TagTone.done
                              : TagTone.neutral,
                          icon: LucideIcons.sparkles,
                        ),
                        TagPill(
                          key: const ValueKey('observatory-hud-pin-vault'),
                          label:
                              'PIN-VAULT ${obs.pinVaultStatus.toUpperCase()}',
                          tone: switch (obs.pinVaultStatus.toLowerCase()) {
                            'unlocked' => TagTone.done,
                            'locked' => TagTone.working,
                            _ => TagTone.neutral,
                          },
                          icon: LucideIcons.shieldCheck,
                        ),
                        TagPill(
                          key: const ValueKey('observatory-hud-pool'),
                          label: obs.poolRamLimitMb > 0
                              ? 'POOL ${obs.activeCompartments}/${obs.parkedCompartments} · ${obs.poolRamUsedMb.toStringAsFixed(0)}/${obs.poolRamLimitMb.toStringAsFixed(0)}MB'
                              : 'POOL ${obs.activeCompartments}/${obs.parkedCompartments} · ${obs.poolRamUsedMb.toStringAsFixed(0)}MB',
                          tone: obs.activeCompartments > 0
                              ? TagTone.working
                              : TagTone.neutral,
                          icon: LucideIcons.cpu,
                        ),
                        Container(
                          key: const ValueKey('observatory-hud-replicas'),
                          padding: const EdgeInsets.symmetric(
                            horizontal: 8,
                            vertical: 4,
                          ),
                          decoration: BoxDecoration(
                            color: c.accentTint,
                            borderRadius: BorderRadius.circular(tokens.pill),
                            border: Border.all(
                              color: c.accent.withValues(alpha: 0.35),
                            ),
                          ),
                          child: Row(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              SizedBox(
                                width: 13,
                                height: 13,
                                child: SvgPicture.asset(
                                  'assets/icons/lan_mesh_node.svg',
                                  colorFilter: ColorFilter.mode(
                                    c.accent,
                                    BlendMode.srcIn,
                                  ),
                                ),
                              ),
                              const SizedBox(width: 5),
                              Text(
                                obs.replicaStatus.isNotEmpty
                                    ? '${obs.activeReplica.toUpperCase()} · ${obs.replicaStatus.toUpperCase()}'
                                    : obs.activeReplica.toUpperCase(),
                                style: UiType.tabularStyle(
                                  11.5,
                                  weight: FontWeight.w600,
                                  color: c.accent,
                                ),
                              ),
                            ],
                          ),
                        ),
                      ],
                      if (_highlightedTraceId != null &&
                          _highlightedTraceId!.isNotEmpty)
                        TagPill(
                          label: 'TRACE $_highlightedTraceId',
                          tone: TagTone.done,
                          icon: LucideIcons.gitCommitHorizontal,
                        ),
                    ],
                  ),
                ),
              ),
            if (_effectiveShowTimeline && !widget.compact)
              Positioned(
                left: 16,
                right: inspectorOpen && !narrowInspector ? 404 : 16,
                bottom: inspectorOpen && narrowInspector
                    ? math.min(constraints.maxHeight * 0.52, 360.0) + 24
                    : 14,
                child: _buildTimelineScrubber(c, tokens),
              ),
            if (inspectorOpen)
              Positioned(
                top: narrowInspector ? null : 14,
                left: narrowInspector ? 14 : null,
                right: 14,
                bottom: 14,
                width: narrowInspector ? null : 376,
                height: narrowInspector
                    ? math.min(constraints.maxHeight * 0.52, 360.0)
                    : null,
                child: UiSharedAxisTransition(
                  contentKey: _inspection!.elementId,
                  axis: narrowInspector ? Axis.vertical : Axis.horizontal,
                  child: BrainInspectorDrawer(
                    inspection: _inspection!,
                    isLoading: _inspectionLoading,
                    highlightedTraceId: _highlightedTraceId,
                    onSelectTrace: (trace) {
                      _rebuild(() => _highlightedTraceId = trace);
                    },
                    onClearTrace: () {
                      _rebuild(() => _highlightedTraceId = null);
                    },
                    onClose: () {
                      _rebuild(() {
                        _inspection = null;
                        _selectedId = null;
                        _highlightedTraceId = null;
                        _rotationPausedByUser = false;
                      });
                    },
                  ),
                ),
              ),
          ],
        );
      },
    );

    if (widget.ambientOpacity < 1.0) {
      return Opacity(
        opacity: widget.ambientOpacity.clamp(0.0, 1.0),
        child: body,
      );
    }
    return body;
  }

}
