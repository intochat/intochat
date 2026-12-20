import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:mix/mix.dart';

import '../colors/ui_colors.dart';
import '../tokens/ui_tokens.dart';
import 'ui_theme.dart';

export '../tokens/ui_tokens.dart' show UiDensity;

part 'mix_theme_seeds.dart';

enum UiRadiusScale {
  sharp(0.4),
  fluent(1.0),
  pill(1.8);

  const UiRadiusScale(this.factor);

  final double factor;
}

enum UiMotionMode {
  snappy(0.72),
  spring(1.0),
  reduced(0.0);

  const UiMotionMode(this.durationFactor);

  final double durationFactor;
}

double contrastRatio(Color a, Color b) {
  final l1 = a.computeLuminance();
  final l2 = b.computeLuminance();
  final lighter = math.max(l1, l2);
  final darker = math.min(l1, l2);
  return (lighter + 0.05) / (darker + 0.05);
}

Color deriveOnAccent(Color accent) {
  const lightInk = Color(0xFFFFFFFF);
  const darkInk = Color(0xFF17140F);
  return contrastRatio(accent, lightInk) >= contrastRatio(accent, darkInk)
      ? lightInk
      : darkInk;
}

String wcagContrastGrade(double ratio) {
  if (ratio >= 7.0) return 'AAA';
  if (ratio >= 4.5) return 'AA';
  if (ratio >= 3.0) return 'AA Large';
  return 'Fail';
}

abstract final class UiMixTokens {
  static Color _accent(BuildContext context) => UiColors.of(context).accent;
  static Color _accentHover(BuildContext context) =>
      UiColors.of(context).accentHover;
  static Color _accentTint(BuildContext context) =>
      UiColors.of(context).accentTint;
  static Color _accentCopy(BuildContext context) =>
      UiColors.of(context).accentCopy;
  static Color _onAccent(BuildContext context) => UiColors.of(context).onAccent;
  static Color _focus(BuildContext context) => UiColors.of(context).focus;

  static Color _page(BuildContext context) => UiColors.of(context).page;
  static Color _elevated(BuildContext context) => UiColors.of(context).elevated;
  static Color _surface(BuildContext context) => UiColors.of(context).surface;
  static Color _recessed(BuildContext context) => UiColors.of(context).recessed;

  static Color _strong(BuildContext context) => UiColors.of(context).strong;
  static Color _body(BuildContext context) => UiColors.of(context).body;
  static Color _muted(BuildContext context) => UiColors.of(context).muted;
  static Color _subtle(BuildContext context) => UiColors.of(context).subtle;
  static Color _ink(BuildContext context) => UiColors.of(context).ink;
  static Color _onInk(BuildContext context) => UiColors.of(context).onInk;
  static Color _hairline(BuildContext context) => UiColors.of(context).hairline;
  static Color _borderInput(BuildContext context) =>
      UiColors.of(context).inputBorder;
  static Color _borderStrong(BuildContext context) =>
      UiColors.of(context).borderStrong;
  static Color _hoverOverlay(BuildContext context) =>
      UiColors.of(context).hoverOverlay;
  static Color _selectedOverlay(BuildContext context) =>
      UiColors.of(context).selectedOverlay;

  static Color _done(BuildContext context) => UiColors.of(context).done;
  static Color _doneBg(BuildContext context) => UiColors.of(context).doneBg;
  static Color _working(BuildContext context) => UiColors.of(context).working;
  static Color _workingBg(BuildContext context) =>
      UiColors.of(context).workingBg;
  static Color _error(BuildContext context) => UiColors.of(context).error;
  static Color _errorBg(BuildContext context) => UiColors.of(context).errorBg;

  static double _spaceSmall(BuildContext context) =>
      UiTokens.of(context).spaceSmall;
  static double _spaceMedium(BuildContext context) =>
      UiTokens.of(context).spaceMedium;
  static double _spaceLarge(BuildContext context) =>
      UiTokens.of(context).spaceLarge;
  static double _controlHeightSm(BuildContext context) =>
      UiTokens.of(context).buttonSmallHeight;
  static double _controlHeightMd(BuildContext context) =>
      UiTokens.of(context).buttonHeight;
  static double _controlHeightLg(BuildContext context) =>
      UiTokens.of(context).buttonLargeHeight;
  static double _iconButtonMd(BuildContext context) =>
      UiTokens.of(context).iconButtonSize;
  static double _iconButtonSm(BuildContext context) =>
      UiTokens.of(context).iconButtonSmallSize;
  static double _rowHeight(BuildContext context) =>
      UiTokens.of(context).rowHeight;
  static double _rowTableHeight(BuildContext context) =>
      UiTokens.of(context).rowTableHeight;
  static double _controlPadXSm(BuildContext context) =>
      UiTokens.of(context).controlPadXSm;
  static double _controlPadXMd(BuildContext context) =>
      UiTokens.of(context).controlPadXMd;
  static double _cardPad(BuildContext context) => UiTokens.of(context).cardPad;
  static double _sheetPad(BuildContext context) =>
      UiTokens.of(context).sheetPad;

  static Radius _smallRadius(BuildContext context) =>
      Radius.circular(UiTokens.of(context).radiusSmall);
  static Radius _controlRadius(BuildContext context) =>
      Radius.circular(UiTokens.of(context).controlRadius);
  static Radius _fieldRadius(BuildContext context) =>
      Radius.circular(UiTokens.of(context).fieldRadius);
  static Radius _cardRadius(BuildContext context) =>
      Radius.circular(UiTokens.of(context).card);
  static Radius _surfaceRadius(BuildContext context) =>
      Radius.circular(UiTokens.of(context).surfaceRadius);
  static Radius _pillRadius(BuildContext context) =>
      Radius.circular(UiTokens.of(context).pill);

  static Duration _fastDuration(BuildContext context) =>
      UiTokens.of(context).fast;
  static Duration _baseDuration(BuildContext context) =>
      UiTokens.of(context).base;
  static Duration _slowDuration(BuildContext context) =>
      UiTokens.of(context).slow;

  static const accent = ContextToken<Color>(_accent);
  static const accentHover = ContextToken<Color>(_accentHover);
  static const accentTint = ContextToken<Color>(_accentTint);
  static const accentCopy = ContextToken<Color>(_accentCopy);
  static const onAccent = ContextToken<Color>(_onAccent);
  static const focus = ContextToken<Color>(_focus);

  static const page = ContextToken<Color>(_page);
  static const elevated = ContextToken<Color>(_elevated);
  static const surface = ContextToken<Color>(_surface);
  static const recessed = ContextToken<Color>(_recessed);

  static const strong = ContextToken<Color>(_strong);
  static const body = ContextToken<Color>(_body);
  static const muted = ContextToken<Color>(_muted);
  static const subtle = ContextToken<Color>(_subtle);
  static const ink = ContextToken<Color>(_ink);
  static const onInk = ContextToken<Color>(_onInk);
  static const hairline = ContextToken<Color>(_hairline);
  static const borderInput = ContextToken<Color>(_borderInput);
  static const borderStrong = ContextToken<Color>(_borderStrong);
  static const hoverOverlay = ContextToken<Color>(_hoverOverlay);
  static const selectedOverlay = ContextToken<Color>(_selectedOverlay);

  static const done = ContextToken<Color>(_done);
  static const doneBg = ContextToken<Color>(_doneBg);
  static const working = ContextToken<Color>(_working);
  static const workingBg = ContextToken<Color>(_workingBg);
  static const error = ContextToken<Color>(_error);
  static const errorBg = ContextToken<Color>(_errorBg);

  static const spaceSmall = ContextToken<double>(_spaceSmall);
  static const spaceMedium = ContextToken<double>(_spaceMedium);
  static const spaceLarge = ContextToken<double>(_spaceLarge);
  static const controlHeightSm = ContextToken<double>(_controlHeightSm);
  static const controlHeightMd = ContextToken<double>(_controlHeightMd);
  static const controlHeightLg = ContextToken<double>(_controlHeightLg);
  static const iconButtonMd = ContextToken<double>(_iconButtonMd);
  static const iconButtonSm = ContextToken<double>(_iconButtonSm);
  static const rowHeight = ContextToken<double>(_rowHeight);
  static const rowTableHeight = ContextToken<double>(_rowTableHeight);
  static const controlPadXSm = ContextToken<double>(_controlPadXSm);
  static const controlPadXMd = ContextToken<double>(_controlPadXMd);
  static const cardPad = ContextToken<double>(_cardPad);
  static const sheetPad = ContextToken<double>(_sheetPad);

  static const smallRadius = ContextToken<Radius>(_smallRadius);
  static const controlRadius = ContextToken<Radius>(_controlRadius);
  static const fieldRadius = ContextToken<Radius>(_fieldRadius);
  static const cardRadius = ContextToken<Radius>(_cardRadius);
  static const surfaceRadius = ContextToken<Radius>(_surfaceRadius);
  static const pillRadius = ContextToken<Radius>(_pillRadius);

  static const fastDuration = ContextToken<Duration>(_fastDuration);
  static const baseDuration = ContextToken<Duration>(_baseDuration);
  static const slowDuration = ContextToken<Duration>(_slowDuration);

  static T resolveOr<T>(BuildContext context, MixToken<T> token, T fallback) {
    final scope = MixScope.maybeOf(context, 'tokens');
    if (scope == null || scope.tokens?[token] == null) return fallback;
    return scope.getToken(token, context);
  }
}

@immutable
typedef IcTokens = UiMixTokens;

final class UiSeedThemeScope extends StatelessWidget {
  const UiSeedThemeScope({
    super.key,
    required this.seeds,
    required this.child,
    this.wrapTheme = true,
  });

  final UiThemeSeeds seeds;
  final Widget child;
  final bool wrapTheme;

  @override
  Widget build(BuildContext context) {
    final scoped = MixScope(
      tokens: seeds.toMixTokens(),
      child: UiThemeScope(brightness: seeds.brightness, child: child),
    );
    if (!wrapTheme) return scoped;
    return Theme(data: seeds.toThemeData(), child: scoped);
  }
}
