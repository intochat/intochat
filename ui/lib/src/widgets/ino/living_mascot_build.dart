part of 'living_mascot.dart';

extension _LivingMascotBuild on _LivingMascotState {
  Widget _buildMascot(BuildContext context) {
    final persona = _personaState;
    final mascot = widget.effectiveMascot;
    final profile = MascotPersonas.of(mascot);
    final halo = LivingMascot.personaColorFor(persona, mascot: mascot);
    final reducedMotion = _isReducedMotion(context);
    final clampedAudio = _audioLevel;
    final interactiveScale = _pressed
        ? 0.92
        : _hovered
        ? 1.06
        : 1.0;
    final blinkSquash = _microBlink && !reducedMotion ? 0.97 : 1.0;
    final totalScale = (interactiveScale + (clampedAudio * 0.12)) * blinkSquash;
    final resolvedAsset = widget.assetPath ?? profile.lottieArchivePath;
    final assistantState = widget.assistantState;
    final overlayMarker = assistantState?.overlayMarker;
    final statusLabel =
        assistantState?.label ??
        profile.labelFor(
          persona,
          matchPersonalityFlavor: widget.effectiveMatchFlavor,
        );
    final isVoiceActive =
        persona == InoPersonaState.listening ||
        persona == InoPersonaState.speaking;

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
          _rebuild(() => _cursorTilt = Offset(dx, dy));
        },
        onExit: (_) {
          if (_cursorTilt != Offset.zero) {
            _rebuild(() => _cursorTilt = Offset.zero);
          }
        },
        child: NakedButton(
          onPressed: widget.onTap,
          onLongPress: widget.onLongPress,
          onHoverChange: (h) {
            if (_hovered != h) {
              _rebuild(() => _hovered = h);
              widget.controller?.setInteraction(hovered: h);
            }
          },
          onPressChange: (p) {
            if (_pressed != p) {
              _rebuild(() => _pressed = p);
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
                      final ringAlpha = isVoiceActive
                          ? (0.22 + (wave * 0.16) + (clampedAudio * 0.25))
                                .clamp(0.0, 0.72)
                          : 0.0;
                      return SizedBox(
                        width: widget.size,
                        height: widget.size,
                        child: Stack(
                          alignment: Alignment.center,
                          clipBehavior: Clip.none,
                          children: [
                            Positioned(
                              bottom: 2,
                              child: Container(
                                width: widget.size * 0.54,
                                height: widget.size * 0.14,
                                decoration: BoxDecoration(
                                  borderRadius: BorderRadius.circular(999),
                                  boxShadow: [
                                    BoxShadow(
                                      color: Colors.black.withValues(
                                        alpha: _hovered ? 0.20 : 0.14,
                                      ),
                                      blurRadius: 12,
                                      spreadRadius: 1,
                                    ),
                                  ],
                                ),
                              ),
                            ),
                            if (isVoiceActive)
                              IgnorePointer(
                                child: Container(
                                  width:
                                      widget.size *
                                      (0.92 +
                                          (wave * 0.06) +
                                          (clampedAudio * 0.08)),
                                  height:
                                      widget.size *
                                      (0.92 +
                                          (wave * 0.06) +
                                          (clampedAudio * 0.08)),
                                  decoration: BoxDecoration(
                                    shape: BoxShape.circle,
                                    border: Border.all(
                                      color: activeColor.withValues(
                                        alpha: ringAlpha,
                                      ),
                                      width: 2.0 + (clampedAudio * 1.5),
                                    ),
                                  ),
                                ),
                              ),
                            UiLottie(
                              key: ValueKey(resolvedAsset),
                              asset: resolvedAsset,
                              markerName: persona.name,
                              width: widget.size,
                              height: widget.size,
                              loop: persona != InoPersonaState.happy,
                              autoplay: !reducedMotion,
                              fallbackIcon: LivingMascot.fallbackIconForPersona(
                                persona,
                              ),
                              fallbackColor: activeColor,
                            ),
                            if (overlayMarker != null)
                              IgnorePointer(
                                child: UiLottie(
                                  key: ValueKey(
                                    '${MascotAssistantState.sharedOverlayAsset}:$overlayMarker',
                                  ),
                                  asset:
                                      MascotAssistantState.sharedOverlayAsset,
                                  markerName: overlayMarker,
                                  width: widget.size,
                                  height: widget.size,
                                  loop: assistantState!.loop,
                                  autoplay: !reducedMotion,
                                ),
                              ),
                          ],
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
