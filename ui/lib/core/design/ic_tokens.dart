import 'package:flutter/widgets.dart';

@immutable
final class IcSpacing {
  const IcSpacing({
    this.p4 = 4,
    this.p6 = 6,
    this.p8 = 8,
    this.p10 = 10,
    this.p12 = 12,
    this.p14 = 14,
    this.p16 = 16,
    this.p20 = 20,
    this.p24 = 24,
    this.controlSm = 28,
    this.controlMd = 34,
    this.controlLg = 40,
  });

  final double p4;
  final double p6;
  final double p8;
  final double p10;
  final double p12;
  final double p14;
  final double p16;
  final double p20;
  final double p24;
  final double controlSm;
  final double controlMd;
  final double controlLg;

  static const standard = IcSpacing();
}

@immutable
final class IcRadii {
  const IcRadii({
    this.sm = 6,
    this.button = 8,
    this.input = 9,
    this.card = 12,
    this.window = 16,
    this.pill = 999,
  });

  final double sm;
  final double button;
  final double input;
  final double card;
  final double window;
  final double pill;

  static const standard = IcRadii();
}

@immutable
final class IcMotion {
  const IcMotion({
    this.micro = const Duration(milliseconds: 110),
    this.panel = const Duration(milliseconds: 190),
    this.window = const Duration(milliseconds: 240),
    this.pulse = const Duration(milliseconds: 1400),
    this.easeOut = const Cubic(0.2, 0.8, 0.2, 1.0),
    this.windowCurve = const Cubic(0.16, 1.0, 0.3, 1.0),
  });

  final Duration micro;
  final Duration panel;
  final Duration window;
  final Duration pulse;
  final Curve easeOut;
  final Curve windowCurve;

  static const standard = IcMotion();
  static const reduced = IcMotion(
    micro: Duration.zero,
    panel: Duration.zero,
    window: Duration.zero,
    pulse: Duration.zero,
  );
}
