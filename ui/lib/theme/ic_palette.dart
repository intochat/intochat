import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/figcraft_tokens.g.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette_presets.dart';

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
    required this.surfaceElevated,
    required this.recessed,
    required this.border,
    required this.borderStrong,
    required this.ink,
    required this.inkSecondary,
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
    required this.focusRingInner,
    required this.focusRingOuter,
    required this.scrim,
    this.vellum = IcSemantic.surfaceVellum,
    this.vellumSidebar = IcSemantic.surfaceVellumSidebar,
    this.vellumPill = IcSemantic.surfaceVellumPill,
    this.borderSpecular = IcSemantic.borderSpecular,
    this.borderSpecular2 = IcSemantic.borderSpecular2,
    this.overlayHover = IcSemantic.overlayHover,
    this.overlaySelected = IcSemantic.overlaySelected,
    this.destructiveBtn = IcSemantic.statusDestructiveBtn,
    this.windowFocusHalo = IcSemantic.windowFocusHalo,
    this.contrastWell = IcFoundation.contrastWellLight,
    this.surfaceInk = IcSemantic.surfaceInk,
    this.inkOnInk = IcSemantic.inkOnInk,
  });

  final Color canvas;
  final Color rail;
  final Color surface;
  final Color surfaceElevated;
  final Color recessed;
  final Color border;
  final Color borderStrong;
  final Color ink;
  final Color inkSecondary;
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
  final Color focusRingInner;
  final Color focusRingOuter;
  final Color scrim;
  final Color vellum;
  final Color vellumSidebar;
  final Color vellumPill;
  final Color borderSpecular;
  final Color borderSpecular2;
  final Color overlayHover;
  final Color overlaySelected;
  final Color destructiveBtn;
  final Color windowFocusHalo;
  final Color contrastWell;
  final Color surfaceInk;
  final Color inkOnInk;

  Color get surfaceSubtle => recessed;

  static const warmPaper = IcPalette(
    canvas: IcSemantic.surfacePage,
    rail: IcSemantic.surfaceSunk,
    surface: IcSemantic.surfaceCard,
    surfaceElevated: IcSemantic.surfaceElevated,
    recessed: IcSemantic.surfaceSunk,
    border: IcSemantic.borderHairline,
    borderStrong: IcSemantic.borderInput,
    ink: IcSemantic.inkStrong,
    inkSecondary: IcSemantic.inkBody,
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
    focusRingInner: IcSemantic.focusRingInner,
    focusRingOuter: IcSemantic.focusRingOuter,
    scrim: IcSemantic.scrim,
    vellum: IcSemantic.surfaceVellum,
    vellumSidebar: IcSemantic.surfaceVellumSidebar,
    vellumPill: IcSemantic.surfaceVellumPill,
    borderSpecular: IcSemantic.borderSpecular,
    borderSpecular2: IcSemantic.borderSpecular2,
    overlayHover: IcSemantic.overlayHover,
    overlaySelected: IcSemantic.overlaySelected,
    destructiveBtn: IcSemantic.statusDestructiveBtn,
    windowFocusHalo: IcSemantic.windowFocusHalo,
    surfaceInk: IcSemantic.surfaceInk,
    inkOnInk: IcSemantic.inkOnInk,
  );

  static const obsidianInk = IcPalette(
    canvas: IcSemanticWarmInkDark.surfacePage,
    rail: IcSemanticWarmInkDark.surfaceSunk,
    surface: IcSemanticWarmInkDark.surfaceCard,
    surfaceElevated: IcSemanticWarmInkDark.surfaceElevated,
    recessed: IcSemanticWarmInkDark.surfaceSunk,
    border: IcSemanticWarmInkDark.borderHairline,
    borderStrong: IcSemanticWarmInkDark.borderInput,
    ink: IcSemanticWarmInkDark.inkStrong,
    inkSecondary: IcSemanticWarmInkDark.inkBody,
    inkMuted: IcSemanticWarmInkDark.inkMuted,
    inkSubtle: IcSemanticWarmInkDark.inkSubtle,
    accent: IcSemanticWarmInkDark.accentPrimary,
    accentHover: IcSemanticWarmInkDark.accentHover,
    accentSoft: IcSemanticWarmInkDark.accentTint,
    onAccent: IcSemanticWarmInkDark.inkOnAccent,
    bubbleMine: IcSemanticWarmInkDark.surfaceBubbleMine,
    onBubbleMine: IcSemanticWarmInkDark.inkOnBubbleMine,
    thinking: IcSemanticWarmInkDark.statusWorking,
    thinkingSoft: IcSemanticWarmInkDark.statusWorkingBg,
    signalActive: IcSemanticWarmInkDark.accentPrimary,
    done: IcSemanticWarmInkDark.statusDone,
    doneSoft: IcSemanticWarmInkDark.statusDoneBg,
    fault: IcSemanticWarmInkDark.statusError,
    faultSoft: IcSemanticWarmInkDark.statusErrorBg,
    focusRing: IcSemanticWarmInkDark.accentRing,
    focusRingInner: IcSemanticWarmInkDark.focusRingInner,
    focusRingOuter: IcSemanticWarmInkDark.focusRingOuter,
    scrim: IcSemanticWarmInkDark.scrim,
    vellum: IcSemanticWarmInkDark.surfaceVellum,
    vellumSidebar: IcSemanticWarmInkDark.surfaceVellumSidebar,
    vellumPill: IcSemanticWarmInkDark.surfaceVellumPill,
    borderSpecular: IcSemanticWarmInkDark.borderSpecular,
    borderSpecular2: IcSemanticWarmInkDark.borderSpecular2,
    overlayHover: IcSemanticWarmInkDark.overlayHover,
    overlaySelected: IcSemanticWarmInkDark.overlaySelected,
    destructiveBtn: IcSemanticWarmInkDark.statusDestructiveBtn,
    windowFocusHalo: IcSemanticWarmInkDark.windowFocusHalo,
    surfaceInk: IcSemanticWarmInkDark.surfaceInk,
    inkOnInk: IcSemanticWarmInkDark.inkOnInk,
  );

  static IcPalette forPreset(String preset, Brightness brightness) {
    final dark = brightness == Brightness.dark;
    return switch (preset.trim().toLowerCase()) {
      'warm-ink' || 'linear-carbon' => obsidianInk,
      'nordic-slate' || 'nordic-tactical' =>
        dark
            ? IcPalettePresets.nordicSlateDark
            : IcPalettePresets.nordicSlateLight,
      'forest-moss' || 'cyber-synaptic' =>
        dark
            ? IcPalettePresets.forestMossDark
            : IcPalettePresets.forestMossLight,
      'terracotta' =>
        dark
            ? IcPalettePresets.terracottaDark
            : IcPalettePresets.terracottaLight,
      'amethyst' =>
        dark ? IcPalettePresets.amethystDark : IcPalettePresets.amethystLight,
      'monochrome' =>
        dark
            ? IcPalettePresets.monochromeDark
            : IcPalettePresets.monochromeLight,
      _ => dark ? obsidianInk : warmPaper,
    };
  }

  Color resolveAccent(String? tokenOrHex) {
    if (tokenOrHex == null || tokenOrHex.trim().isEmpty) return accent;
    final raw = tokenOrHex.trim().toLowerCase();
    if (raw.startsWith('#') && raw.length == 7) {
      final parsed = int.tryParse(raw.substring(1), radix: 16);
      if (parsed != null) return Color(0xFF000000 | parsed);
    }
    return switch (raw) {
      'primary' || 'blue' => accent,
      'green' || 'success' => done,
      'amber' || 'warning' || 'orange' => thinking,
      'red' || 'danger' || 'rose' => fault,
      'purple' ||
      'amethyst' ||
      'indigo' => IcSemanticAmethystLight.accentPrimary,
      'cyan' || 'teal' => IcSemanticNordicSlateDark.accentPrimary,
      'pink' => IcFoundation.accentPink,
      'neutral' || 'muted' => inkMuted,
      _ => accent,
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
        fill: pressed
            ? Color.lerp(accentHover, const Color(0xFF000000), 0.16)!
            : hovered
            ? accentHover
            : accent,
        ink: onAccent,
      ),
      IcButtonTone.secondary => IcButtonSurface(
        fill: pressed
            ? overlaySelected
            : hovered
            ? recessed
            : surface,
        ink: ink,
        border: hovered || pressed ? borderStrong : border,
      ),
      IcButtonTone.soft => IcButtonSurface(
        fill: pressed ? accent.withValues(alpha: 0.22) : accentSoft,
        ink: accent,
        border: hovered ? accent.withValues(alpha: 0.35) : null,
      ),
      IcButtonTone.ghost => IcButtonSurface(
        fill: pressed
            ? overlaySelected
            : hovered
            ? overlayHover
            : const Color(0x00000000),
        ink: hovered || pressed ? ink : inkMuted,
      ),
      IcButtonTone.danger => IcButtonSurface(
        fill: pressed
            ? fault.withValues(alpha: 0.18)
            : hovered
            ? faultSoft
            : surface,
        ink: fault,
        border: fault.withValues(alpha: 0.35),
      ),
      IcButtonTone.dangerPrimary => IcButtonSurface(
        fill: pressed
            ? Color.lerp(destructiveBtn, const Color(0xFF000000), 0.22)!
            : hovered
            ? Color.lerp(destructiveBtn, const Color(0xFF000000), 0.10)!
            : destructiveBtn,
        ink: onAccent,
      ),
      IcButtonTone.link => IcButtonSurface(
        fill: const Color(0x00000000),
        ink: hovered || pressed ? accentHover : accent,
      ),
    };
    if (!enabled) {
      return IcButtonSurface(
        fill: base.fill.withValues(alpha: 0.42),
        ink: inkSubtle,
        border: base.border?.withValues(alpha: 0.45),
      );
    }
    return base;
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
