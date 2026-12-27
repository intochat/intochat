import 'package:flutter/widgets.dart';

import 'figcraft_tokens.g.dart';

enum IcButtonTone {
  primary,
  secondary,
  soft,
  ghost,
  danger,
  dangerPrimary,
  link,
}

enum IcStatusTone { neutral, accent, thinking, done, fault }

@immutable
final class IcButtonSurface {
  const IcButtonSurface({required this.fill, required this.ink, this.border});

  final Color fill;
  final Color ink;
  final Color? border;
}

@immutable
final class IcPalette {
  const IcPalette({
    required this.canvas,
    required this.rail,
    required this.surface,
    required this.recessed,
    required this.border,
    required this.borderStrong,
    required this.ink,
    required this.inkMuted,
    required this.inkSubtle,
    required this.accent,
    required this.accentHover,
    required this.accentSoft,
    required this.onAccent,
    required this.bubbleMine,
    required this.onBubbleMine,
    required this.thinking,
    required this.thinkingSoft,
    required this.signalActive,
    required this.done,
    required this.doneSoft,
    required this.fault,
    required this.faultSoft,
    required this.focusRing,
    required this.scrim,
  });

  final Color canvas;
  final Color rail;
  final Color surface;
  final Color recessed;
  final Color border;
  final Color borderStrong;
  final Color ink;
  final Color inkMuted;
  final Color inkSubtle;
  final Color accent;
  final Color accentHover;
  final Color accentSoft;
  final Color onAccent;
  final Color bubbleMine;
  final Color onBubbleMine;
  final Color thinking;
  final Color thinkingSoft;
  final Color signalActive;
  final Color done;
  final Color doneSoft;
  final Color fault;
  final Color faultSoft;
  final Color focusRing;
  final Color scrim;

  static const warmPaper = IcPalette(
    canvas: IcSemantic.surfacePage,
    rail: IcSemantic.surfaceSunk,
    surface: IcSemantic.surfaceCard,
    recessed: IcSemantic.surfaceSunk,
    border: IcSemantic.borderHairline,
    borderStrong: IcSemantic.borderInput,
    ink: IcSemantic.inkStrong,
    inkMuted: IcSemantic.inkMuted,
    inkSubtle: IcSemantic.inkSubtle,
    accent: IcSemantic.accentPrimary,
    accentHover: IcSemantic.accentHover,
    accentSoft: IcSemantic.accentTint,
    onAccent: IcSemantic.inkOnAccent,
    bubbleMine: IcSemantic.surfaceBubbleMine,
    onBubbleMine: IcSemantic.inkOnBubbleMine,
    thinking: IcSemantic.statusWorking,
    thinkingSoft: IcSemantic.statusWorkingBg,
    signalActive: IcSemantic.accentPrimary,
    done: IcSemantic.statusDone,
    doneSoft: IcSemantic.statusDoneBg,
    fault: IcSemantic.statusError,
    faultSoft: IcSemantic.statusErrorBg,
    focusRing: IcSemantic.accentRing,
    scrim: Color(0x6617140F),
  );

  static const obsidianInk = IcPalette(
    canvas: IcSemanticWarmPaperDark.surfacePage,
    rail: IcSemanticWarmPaperDark.surfaceSunk,
    surface: IcSemanticWarmPaperDark.surfaceCard,
    recessed: IcSemanticWarmPaperDark.surfaceSunk,
    border: IcSemanticWarmPaperDark.borderHairline,
    borderStrong: IcSemanticWarmPaperDark.borderInput,
    ink: IcSemanticWarmPaperDark.inkStrong,
    inkMuted: IcSemanticWarmPaperDark.inkMuted,
    inkSubtle: IcSemanticWarmPaperDark.inkSubtle,
    accent: IcSemanticWarmPaperDark.accentPrimary,
    accentHover: IcSemanticWarmPaperDark.accentHover,
    accentSoft: IcSemanticWarmPaperDark.accentTint,
    onAccent: IcSemanticWarmPaperDark.inkOnAccent,
    bubbleMine: IcSemanticWarmPaperDark.surfaceBubbleMine,
    onBubbleMine: IcSemanticWarmPaperDark.inkOnBubbleMine,
    thinking: IcSemanticWarmPaperDark.statusWorking,
    thinkingSoft: IcSemanticWarmPaperDark.statusWorkingBg,
    signalActive: IcSemanticWarmPaperDark.accentPrimary,
    done: IcSemanticWarmPaperDark.statusDone,
    doneSoft: IcSemanticWarmPaperDark.statusDoneBg,
    fault: IcSemanticWarmPaperDark.statusError,
    faultSoft: IcSemanticWarmPaperDark.statusErrorBg,
    focusRing: IcSemanticWarmPaperDark.accentRing,
    scrim: Color(0x99000000),
  );

  static IcPalette forPreset(String preset, Brightness brightness) {
    final dark = brightness == Brightness.dark;
    return switch (preset.trim().toLowerCase()) {
      'linear-carbon' => const IcPalette(
        canvas: IcSemanticLinearCarbonDark.surfacePage,
        rail: IcSemanticLinearCarbonDark.surfaceSunk,
        surface: IcSemanticLinearCarbonDark.surfaceCard,
        recessed: IcSemanticLinearCarbonDark.surfaceSunk,
        border: IcSemanticLinearCarbonDark.borderHairline,
        borderStrong: IcSemanticLinearCarbonDark.borderInput,
        ink: IcSemanticLinearCarbonDark.inkStrong,
        inkMuted: IcSemanticLinearCarbonDark.inkMuted,
        inkSubtle: IcSemanticLinearCarbonDark.inkSubtle,
        accent: IcSemanticLinearCarbonDark.accentPrimary,
        accentHover: IcSemanticLinearCarbonDark.accentHover,
        accentSoft: IcSemanticLinearCarbonDark.accentTint,
        onAccent: IcSemanticLinearCarbonDark.inkOnAccent,
        bubbleMine: IcSemanticLinearCarbonDark.surfaceBubbleMine,
        onBubbleMine: IcSemanticLinearCarbonDark.inkOnBubbleMine,
        thinking: IcSemanticLinearCarbonDark.statusWorking,
        thinkingSoft: IcSemanticLinearCarbonDark.statusWorkingBg,
        signalActive: IcSemanticLinearCarbonDark.accentPrimary,
        done: IcSemanticLinearCarbonDark.statusDone,
        doneSoft: IcSemanticLinearCarbonDark.statusDoneBg,
        fault: IcSemanticLinearCarbonDark.statusError,
        faultSoft: IcSemanticLinearCarbonDark.statusErrorBg,
        focusRing: IcSemanticLinearCarbonDark.accentRing,
        scrim: Color(0x99000000),
      ),
      'cyber-synaptic' => const IcPalette(
        canvas: IcSemanticCyberSynapticDark.surfacePage,
        rail: IcSemanticCyberSynapticDark.surfaceSunk,
        surface: IcSemanticCyberSynapticDark.surfaceCard,
        recessed: IcSemanticCyberSynapticDark.surfaceSunk,
        border: IcSemanticCyberSynapticDark.borderHairline,
        borderStrong: IcSemanticCyberSynapticDark.borderInput,
        ink: IcSemanticCyberSynapticDark.inkStrong,
        inkMuted: IcSemanticCyberSynapticDark.inkMuted,
        inkSubtle: IcSemanticCyberSynapticDark.inkSubtle,
        accent: IcSemanticCyberSynapticDark.accentPrimary,
        accentHover: IcSemanticCyberSynapticDark.accentHover,
        accentSoft: IcSemanticCyberSynapticDark.accentTint,
        onAccent: IcSemanticCyberSynapticDark.inkOnAccent,
        bubbleMine: IcSemanticCyberSynapticDark.surfaceBubbleMine,
        onBubbleMine: IcSemanticCyberSynapticDark.inkOnBubbleMine,
        thinking: IcSemanticCyberSynapticDark.statusWorking,
        thinkingSoft: IcSemanticCyberSynapticDark.statusWorkingBg,
        signalActive: IcSemanticCyberSynapticDark.accentPrimary,
        done: IcSemanticCyberSynapticDark.statusDone,
        doneSoft: IcSemanticCyberSynapticDark.statusDoneBg,
        fault: IcSemanticCyberSynapticDark.statusError,
        faultSoft: IcSemanticCyberSynapticDark.statusErrorBg,
        focusRing: IcSemanticCyberSynapticDark.accentRing,
        scrim: Color(0x99000000),
      ),
      'nordic-tactical' =>
        dark
            ? const IcPalette(
                canvas: IcSemanticNordicTacticalDark.surfacePage,
                rail: IcSemanticNordicTacticalDark.surfaceSunk,
                surface: IcSemanticNordicTacticalDark.surfaceCard,
                recessed: IcSemanticNordicTacticalDark.surfaceSunk,
                border: IcSemanticNordicTacticalDark.borderHairline,
                borderStrong: IcSemanticNordicTacticalDark.borderInput,
                ink: IcSemanticNordicTacticalDark.inkStrong,
                inkMuted: IcSemanticNordicTacticalDark.inkMuted,
                inkSubtle: IcSemanticNordicTacticalDark.inkSubtle,
                accent: IcSemanticNordicTacticalDark.accentPrimary,
                accentHover: IcSemanticNordicTacticalDark.accentHover,
                accentSoft: IcSemanticNordicTacticalDark.accentTint,
                onAccent: IcSemanticNordicTacticalDark.inkOnAccent,
                bubbleMine: IcSemanticNordicTacticalDark.surfaceBubbleMine,
                onBubbleMine: IcSemanticNordicTacticalDark.inkOnBubbleMine,
                thinking: IcSemanticNordicTacticalDark.statusWorking,
                thinkingSoft: IcSemanticNordicTacticalDark.statusWorkingBg,
                signalActive: IcSemanticNordicTacticalDark.accentPrimary,
                done: IcSemanticNordicTacticalDark.statusDone,
                doneSoft: IcSemanticNordicTacticalDark.statusDoneBg,
                fault: IcSemanticNordicTacticalDark.statusError,
                faultSoft: IcSemanticNordicTacticalDark.statusErrorBg,
                focusRing: IcSemanticNordicTacticalDark.accentRing,
                scrim: Color(0x99000000),
              )
            : const IcPalette(
                canvas: IcSemanticNordicTacticalLight.surfacePage,
                rail: IcSemanticNordicTacticalLight.surfaceSunk,
                surface: IcSemanticNordicTacticalLight.surfaceCard,
                recessed: IcSemanticNordicTacticalLight.surfaceSunk,
                border: IcSemanticNordicTacticalLight.borderHairline,
                borderStrong: IcSemanticNordicTacticalLight.borderInput,
                ink: IcSemanticNordicTacticalLight.inkStrong,
                inkMuted: IcSemanticNordicTacticalLight.inkMuted,
                inkSubtle: IcSemanticNordicTacticalLight.inkSubtle,
                accent: IcSemanticNordicTacticalLight.accentPrimary,
                accentHover: IcSemanticNordicTacticalLight.accentHover,
                accentSoft: IcSemanticNordicTacticalLight.accentTint,
                onAccent: IcSemanticNordicTacticalLight.inkOnAccent,
                bubbleMine: IcSemanticNordicTacticalLight.surfaceBubbleMine,
                onBubbleMine: IcSemanticNordicTacticalLight.inkOnBubbleMine,
                thinking: IcSemanticNordicTacticalLight.statusWorking,
                thinkingSoft: IcSemanticNordicTacticalLight.statusWorkingBg,
                signalActive: IcSemanticNordicTacticalLight.accentPrimary,
                done: IcSemanticNordicTacticalLight.statusDone,
                doneSoft: IcSemanticNordicTacticalLight.statusDoneBg,
                fault: IcSemanticNordicTacticalLight.statusError,
                faultSoft: IcSemanticNordicTacticalLight.statusErrorBg,
                focusRing: IcSemanticNordicTacticalLight.accentRing,
                scrim: Color(0x660F172A),
              ),
      _ => dark ? obsidianInk : warmPaper,
    };
  }

  IcButtonSurface buttonSurface(
    IcButtonTone tone, {
    required bool hovered,
    required bool pressed,
    required bool enabled,
  }) {
    final base = switch (tone) {
      IcButtonTone.primary => IcButtonSurface(
        fill: hovered ? accentHover : accent,
        ink: onAccent,
      ),
      IcButtonTone.secondary => IcButtonSurface(
        fill: hovered ? recessed : surface,
        ink: ink,
        border: hovered ? borderStrong : border,
      ),
      IcButtonTone.soft => IcButtonSurface(
        fill: accentSoft,
        ink: accent,
        border: hovered ? accent.withValues(alpha: 0.35) : null,
      ),
      IcButtonTone.ghost => IcButtonSurface(
        fill: hovered ? recessed : const Color(0x00000000),
        ink: hovered ? ink : inkMuted,
      ),
      IcButtonTone.danger => IcButtonSurface(
        fill: hovered ? faultSoft : surface,
        ink: fault,
        border: fault.withValues(alpha: 0.35),
      ),
      IcButtonTone.dangerPrimary => IcButtonSurface(fill: fault, ink: onAccent),
      IcButtonTone.link => IcButtonSurface(
        fill: const Color(0x00000000),
        ink: hovered ? accentHover : accent,
      ),
    };
    if (!enabled) {
      return IcButtonSurface(
        fill: base.fill.withValues(alpha: 0.5),
        ink: inkSubtle,
        border: base.border?.withValues(alpha: 0.45),
      );
    }
    return pressed
        ? IcButtonSurface(
            fill: base.fill.withValues(alpha: 0.9),
            ink: base.ink,
            border: base.border,
          )
        : base;
  }

  (Color bg, Color fg, Color border) toneColors(IcStatusTone tone) =>
      switch (tone) {
        IcStatusTone.accent => (
          accentSoft,
          accent,
          accent.withValues(alpha: 0.28),
        ),
        IcStatusTone.thinking => (
          thinkingSoft,
          thinking,
          thinking.withValues(alpha: 0.32),
        ),
        IcStatusTone.done => (doneSoft, done, done.withValues(alpha: 0.32)),
        IcStatusTone.fault => (faultSoft, fault, fault.withValues(alpha: 0.32)),
        IcStatusTone.neutral => (recessed, inkMuted, border),
      };
}
