import 'package:flutter/widgets.dart';

enum IcButtonTone { primary, secondary, soft, ghost, danger, dangerPrimary, link }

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
    canvas: Color(0xFFFBFAF7),
    rail: Color(0xFFF2EFE9),
    surface: Color(0xFFFFFFFF),
    recessed: Color(0xFFF5F2EC),
    border: Color(0xFFE4DFD5),
    borderStrong: Color(0xFFCFC8BA),
    ink: Color(0xFF17140F),
    inkMuted: Color(0xFF655E52),
    inkSubtle: Color(0xFF8E8577),
    accent: Color(0xFF1F5EFF),
    accentHover: Color(0xFF174CE0),
    accentSoft: Color(0xFFE7EEFF),
    onAccent: Color(0xFFFFFFFF),
    thinking: Color(0xFFE8A317),
    thinkingSoft: Color(0xFFFFF5DC),
    signalActive: Color(0xFF1F5EFF),
    done: Color(0xFF12A150),
    doneSoft: Color(0xFFE4F7EC),
    fault: Color(0xFFE0402F),
    faultSoft: Color(0xFFFDECE9),
    focusRing: Color(0x551F5EFF),
    scrim: Color(0x6617140F),
  );

  static const obsidianInk = IcPalette(
    canvas: Color(0xFF14120E),
    rail: Color(0xFF0E0C09),
    surface: Color(0xFF211D18),
    recessed: Color(0xFF191612),
    border: Color(0xFF312B23),
    borderStrong: Color(0xFF473F34),
    ink: Color(0xFFF5F2EB),
    inkMuted: Color(0xFFA8A092),
    inkSubtle: Color(0xFF787064),
    accent: Color(0xFF4D82FF),
    accentHover: Color(0xFF6895FF),
    accentSoft: Color(0xFF1B2947),
    onAccent: Color(0xFFFFFFFF),
    thinking: Color(0xFFE8A317),
    thinkingSoft: Color(0xFF33260C),
    signalActive: Color(0xFF4D82FF),
    done: Color(0xFF12A150),
    doneSoft: Color(0xFF0F2B1B),
    fault: Color(0xFFE0402F),
    faultSoft: Color(0xFF381613),
    focusRing: Color(0x664D82FF),
    scrim: Color(0x99000000),
  );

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
      IcButtonTone.dangerPrimary => IcButtonSurface(
        fill: fault,
        ink: onAccent,
      ),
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
        IcStatusTone.accent => (accentSoft, accent, accent.withValues(alpha: 0.28)),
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
