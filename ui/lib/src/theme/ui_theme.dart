import 'package:flutter/material.dart';

import 'mix_tokens.dart' show UiThemeSeeds;
import 'ui_colors.dart';
import 'ui_shadows.dart';
import 'ui_tokens.dart';

/// Text styles for the ambient palette. Colours come from [UiColors.of];
/// families are IntoChat's bundled `Inter` and `InterDisplay` fonts with
/// strict `FontFeature.tabularFigures()` (`tnum`) on metrics, counters,
/// timestamps, table numeric columns, and `neuron://` URIs.
@immutable
final class UiTypeSet {
  const UiTypeSet({
    required this.title,
    required this.heading,
    required this.cardTitle,
    required this.metric,
    required this.body,
    required this.bodyMuted,
    required this.meta,
    required this.metaStrong,
    required this.empty,
    required this.control,
    required this.fieldLabel,
    required this.menuItem,
    required this.menuLabel,
    required this.toast,
    required this.rowTitle,
    required this.caption,
    required this.pageTitle,
    required this.groupLabel,
    required this.help,
  });

  final TextStyle title;
  final TextStyle heading;
  final TextStyle cardTitle;
  final TextStyle metric;
  final TextStyle body;
  final TextStyle bodyMuted;
  final TextStyle meta;
  final TextStyle metaStrong;
  final TextStyle empty;
  final TextStyle control;
  final TextStyle fieldLabel;
  final TextStyle menuItem;
  final TextStyle menuLabel;
  final TextStyle toast;

  /// A 13 px row title.
  final TextStyle rowTitle;

  /// Caption, 12.5 (DESIGN.md type scale).
  final TextStyle caption;

  /// A settings or app page title, 30/800 Inter Display.
  final TextStyle pageTitle;

  /// The UPPERCASE label over a group of rows, 11.5/700.
  final TextStyle groupLabel;

  /// The help line under a row label, 13.5.
  final TextStyle help;
}

abstract final class UiType {
  static const String? fontPackage = null;
  static const sansFamily = 'Inter';
  static const displayFamily = 'InterDisplay';
  static const intochatMonoFamily = 'Inter';
  static const codeFamily = 'Inter';

  /// Package-qualified family names usable from any package.
  static const sans = sansFamily;
  static const display = displayFamily;
  static const mono = intochatMonoFamily;

  static const tabular = [FontFeature.tabularFigures()];

  /// IntoChat display/heading treatment: `InterDisplay`, w700–w800, -0.4
  /// letter-spacing, 1.15 line height (`>= 17px`).
  static TextStyle intochatHeading(TextStyle style) => style.copyWith(
    fontFamily: display,
    fontWeight: style.fontWeight ?? FontWeight.w700,
    letterSpacing: -0.4,
    height: 1.15,
  );

  /// Pins the variable font's `wght` axis to [TextStyle.fontWeight] (default
  /// 400) so bundled fonts render the requested weight.
  static TextStyle withWeightAxis(TextStyle style) => style.copyWith(
    fontVariations: [
      FontVariation(
        'wght',
        (style.fontWeight ?? FontWeight.w400).value.toDouble(),
      ),
    ],
  );

  /// Unified body/UI text builder (`Inter`).
  static TextStyle textStyle(
    double size, {
    FontWeight weight = FontWeight.w400,
    Color? color,
    bool tnum = false,
    double? height,
    double? letterSpacing,
  }) => TextStyle(
    fontFamily: sans,
    fontSize: size,
    fontWeight: weight,
    color: color,
    height: height,
    letterSpacing: letterSpacing ?? (size >= 20 ? -0.2 : 0),
    fontFeatures: tnum ? tabular : null,
  );

  /// Unified display heading builder (`InterDisplay`).
  static TextStyle displayStyle(
    double size, {
    FontWeight weight = FontWeight.w700,
    Color? color,
    double height = 1.15,
    double letterSpacing = -0.4,
  }) => TextStyle(
    fontFamily: display,
    fontSize: size,
    fontWeight: weight,
    color: color,
    letterSpacing: letterSpacing,
    height: height,
  );

  /// Unified tabular/URI style (`Inter` + `tnum`).
  static TextStyle tabularStyle(
    double size, {
    FontWeight weight = FontWeight.w500,
    Color? color,
    double? height,
  }) => TextStyle(
    fontFamily: mono,
    fontSize: size,
    fontWeight: weight,
    color: color,
    height: height,
    fontFeatures: tabular,
  );

  /// Compact tabular code/URI text style (`Inter` + `tnum`, 1.4 line height).
  static TextStyle codeStyle(
    double size, {
    required Color color,
    FontWeight weight = FontWeight.w500,
    double height = 1.4,
  }) => TextStyle(
    fontFamily: monoFamily,
    fontSize: size,
    fontWeight: weight,
    height: height,
    color: color,
    fontFeatures: tabular,
  );

  static UiTypeSet of(BuildContext context) {
    final c = UiColors.of(context);
    TextStyle s(
      TextStyle baseStyle,
      Color color, {
      bool isMono = false,
      bool head = false,
      bool tnum = false,
    }) {
      final isDisplay = head || (baseStyle.fontSize ?? 14) >= 17 && !tnum;
      final style = baseStyle.copyWith(
        fontFamily: isDisplay ? display : (isMono ? mono : sans),
        color: color,
        fontFeatures: (isMono || tnum) ? tabular : baseStyle.fontFeatures,
      );
      return withWeightAxis(head ? intochatHeading(style) : style);
    }

    return UiTypeSet(
      title: s(_title, c.strong),
      heading: s(_heading, c.strong, head: true),
      cardTitle: s(_cardTitle, c.strong),
      metric: s(_metric, c.strong, tnum: true),
      body: s(_body, c.body),
      bodyMuted: s(_bodyMuted, c.muted),
      meta: s(_meta, c.muted, tnum: true),
      metaStrong: s(_metaStrong, c.strong, tnum: true),
      empty: s(_empty, c.strong, head: true),
      control: s(_control, c.strong),
      fieldLabel: s(_fieldLabel, c.strong),
      menuItem: s(_menuItem, c.body),
      menuLabel: s(_menuLabel, c.muted),
      toast: s(_toast, c.body),
      rowTitle: s(_rowTitle, c.strong),
      caption: s(_caption, c.body),
      pageTitle: s(_pageTitle, c.strong, head: true),
      groupLabel: s(_menuLabel, c.muted),
      help: s(_help, c.muted),
    );
  }

  static const monoFamily = sans;
  static const bodyFamily = sans;
  static const bodyFallback = ['Segoe UI Variable Text', 'Segoe UI', 'Roboto'];
  static const monoFallback = bodyFallback;
}

final _pageTitle = TextStyle(
  fontFamily: UiType.display,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 30,
  fontWeight: FontWeight.w800,
  letterSpacing: -0.4,
  height: 1.15,
  color: UiColors.intochatDark.strong,
);

final _help = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 13.5,
  fontWeight: FontWeight.w400,
  color: UiColors.intochatDark.muted,
);

final _title = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 15,
  fontWeight: FontWeight.w600,
  letterSpacing: -0.2,
  color: UiColors.intochatDark.strong,
);

final _heading = TextStyle(
  fontFamily: UiType.display,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 28,
  fontWeight: FontWeight.w800,
  letterSpacing: -0.4,
  height: 1.15,
  color: UiColors.intochatDark.strong,
);

final _cardTitle = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 15,
  fontWeight: FontWeight.w600,
  letterSpacing: -0.15,
  color: UiColors.intochatDark.strong,
);

final _metric = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 15,
  fontWeight: FontWeight.w600,
  letterSpacing: -0.2,
  fontFeatures: UiType.tabular,
  color: UiColors.intochatDark.strong,
);

final _body = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 14,
  height: 1.5,
  color: UiColors.intochatDark.body,
);

final _bodyMuted = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 13,
  height: 1.45,
  color: UiColors.intochatDark.muted,
);

final _meta = TextStyle(
  fontFamily: UiType.mono,
  fontFamilyFallback: UiType.monoFallback,
  fontSize: 12.5,
  fontWeight: FontWeight.w400,
  letterSpacing: 0,
  fontFeatures: UiType.tabular,
  color: UiColors.intochatDark.muted,
);

final _metaStrong = TextStyle(
  fontFamily: UiType.mono,
  fontFamilyFallback: UiType.monoFallback,
  fontSize: 12,
  fontWeight: FontWeight.w600,
  letterSpacing: 0,
  fontFeatures: UiType.tabular,
  color: UiColors.intochatDark.strong,
);

final _empty = TextStyle(
  fontFamily: UiType.display,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 20,
  fontWeight: FontWeight.w700,
  letterSpacing: -0.4,
  height: 1.15,
  color: UiColors.intochatDark.strong,
);

final _control = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 13,
  fontWeight: FontWeight.w600,
  color: UiColors.intochatDark.strong,
);

final _fieldLabel = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 13,
  fontWeight: FontWeight.w600,
  color: UiColors.intochatDark.strong,
);

final _menuItem = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 13,
  fontWeight: FontWeight.w500,
  color: UiColors.intochatDark.strong,
);

final _menuLabel = TextStyle(
  fontFamily: UiType.mono,
  fontFamilyFallback: UiType.monoFallback,
  fontSize: 11.5,
  fontWeight: FontWeight.w700,
  letterSpacing: 0.6,
  fontFeatures: UiType.tabular,
  color: UiColors.intochatDark.strong,
);

final _rowTitle = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 13,
  fontWeight: FontWeight.w500,
  color: UiColors.intochatDark.strong,
);

final _caption = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 12.5,
  fontWeight: FontWeight.w400,
  color: UiColors.intochatDark.body,
);

final _toast = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 13,
  fontWeight: FontWeight.w500,
  color: UiColors.intochatDark.strong,
);

abstract final class UiTheme {
  static const palettes = [
    'intochat',
    'fluent-acrylic',
    'spatial-glass',
    'cyber-synaptic',
    'warm-paper',
    'fluent-warm-mica',
    'linear-carbon',
    'nordic-tactical',
  ];

  /// Normalizes a stored theme preference into a canonical preset wire ID,
  /// mapping legacy v1 names (`midnight` / `paper` -> `warm-paper`,
  /// `lumen` -> `cyber-synaptic`) strictly at preference ingress.
  static String paletteName(String? stored) => switch (stored) {
    'intochat' => 'intochat',
    'warm-paper' || 'dark' || 'midnight' || 'light' || 'paper' => 'warm-paper',
    'lumen' || 'cyber-synaptic' => 'cyber-synaptic',
    'fluent-acrylic' => 'fluent-acrylic',
    'spatial-glass' => 'spatial-glass',
    'fluent-warm-mica' => 'fluent-warm-mica',
    'linear-carbon' => 'linear-carbon',
    'nordic-tactical' => 'nordic-tactical',
    _ => 'intochat',
  };

  static ThemeMode modeFor(String? stored) => switch (stored) {
    'light' || 'paper' => ThemeMode.light,
    'dark' || 'midnight' || 'lumen' => ThemeMode.dark,
    _ => switch (paletteName(stored)) {
      'intochat' || 'warm-paper' => ThemeMode.system,
      _ => ThemeMode.dark,
    },
  };

  /// Light theme for a stored palette, built directly from its [UiColors]
  /// palette so every preset renders its exact identity colors.
  static ThemeData light(
    String? stored, {
    UiDensity density = UiDensity.comfortable,
  }) => fromColors(
    UiColors.forStoredTheme(stored, brightness: Brightness.light),
    density: density,
  );

  /// Dark theme for a stored palette, built directly from its [UiColors]
  /// palette.
  static ThemeData dark(
    String? stored, {
    UiDensity density = UiDensity.comfortable,
  }) => fromColors(
    UiColors.forStoredTheme(stored, brightness: Brightness.dark),
    density: density,
  );

  /// Builds a complete Material 3 [ThemeData] directly from a [UiColors]
  /// palette and [UiTokens] scale (or [density] preset when [tokens] is omitted).
  static ThemeData fromColors(
    UiColors c, {
    UiTokens? tokens,
    UiDensity density = UiDensity.comfortable,
  }) {
    final resolvedTokens = tokens ?? UiTokens.forDensity(density);
    final brightness = c.brightness;
    final scheme = ColorScheme(
      brightness: brightness,
      primary: c.accent,
      onPrimary: c.onAccent,
      primaryContainer: c.accentTint,
      onPrimaryContainer: c.strong,
      secondary: c.accent,
      onSecondary: c.onAccent,
      error: c.error,
      onError: c.onAccent,
      errorContainer: c.errorBg,
      onErrorContainer: c.error,
      surface: c.surface,
      onSurface: c.body,
      onSurfaceVariant: c.muted,
      surfaceContainerLowest: c.surface,
      surfaceContainerLow: c.chrome,
      surfaceContainer: c.recessed,
      surfaceContainerHigh: c.elevated,
      surfaceContainerHighest: c.recessed,
      outline: c.inputBorder,
      outlineVariant: c.hairline,
    );
    final base = ThemeData(
      useMaterial3: true,
      brightness: brightness,
      fontFamily: UiType.sans,
    ).textTheme.apply(bodyColor: c.body, displayColor: c.strong);
    TextStyle? head(TextStyle? t) =>
        t == null ? null : UiType.intochatHeading(t);
    TextStyle? w(TextStyle? t) => t == null ? null : UiType.withWeightAxis(t);
    final textTheme = TextTheme(
      displayLarge: w(head(base.displayLarge)),
      displayMedium: w(head(base.displayMedium)),
      displaySmall: w(head(base.displaySmall)),
      headlineLarge: w(head(base.headlineLarge)),
      headlineMedium: w(head(base.headlineMedium)),
      headlineSmall: w(head(base.headlineSmall)),
      titleLarge: w(head(base.titleLarge)),
      titleMedium: w(base.titleMedium),
      titleSmall: w(base.titleSmall),
      bodyLarge: w(base.bodyLarge?.copyWith(fontSize: 15, height: 1.5)),
      bodyMedium: w(base.bodyMedium?.copyWith(fontSize: 14, height: 1.5)),
      bodySmall: w(base.bodySmall),
      labelLarge: w(base.labelLarge),
      labelMedium: w(base.labelMedium),
      labelSmall: w(base.labelSmall),
    );
    final border = OutlineInputBorder(
      borderRadius: BorderRadius.circular(resolvedTokens.input),
      borderSide: BorderSide(color: c.inputBorder),
    );
    return ThemeData(
      useMaterial3: true,
      brightness: brightness,
      extensions: [resolvedTokens, c],
      colorScheme: scheme,
      fontFamily: UiType.sans,
      scaffoldBackgroundColor: c.page,
      canvasColor: c.page,
      dividerColor: c.hairline,
      textTheme: textTheme,
      appBarTheme: AppBarTheme(
        backgroundColor: c.page,
        foregroundColor: c.strong,
        surfaceTintColor: Colors.transparent,
        elevation: 0,
        scrolledUnderElevation: 0,
        shape: Border(bottom: BorderSide(color: c.hairline)),
      ),
      filledButtonTheme: FilledButtonThemeData(
        style: FilledButton.styleFrom(
          minimumSize: Size(
            resolvedTokens.buttonHeight,
            resolvedTokens.buttonHeight,
          ),
          padding: EdgeInsets.symmetric(
            horizontal: resolvedTokens.controlPadXMd,
            vertical: 8,
          ),
          shape: RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(resolvedTokens.button),
          ),
          textStyle: const TextStyle(
            fontFamily: UiType.sans,
            fontFamilyFallback: UiType.bodyFallback,
            fontSize: 13,
            fontWeight: FontWeight.w600,
          ),
        ),
      ),
      outlinedButtonTheme: OutlinedButtonThemeData(
        style: OutlinedButton.styleFrom(
          minimumSize: Size(
            resolvedTokens.buttonHeight,
            resolvedTokens.buttonHeight,
          ),
          padding: EdgeInsets.symmetric(
            horizontal: resolvedTokens.controlPadXMd,
            vertical: 8,
          ),
          backgroundColor: c.surface,
          foregroundColor: c.strong,
          side: BorderSide(color: c.inputBorder),
          shape: RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(resolvedTokens.button),
          ),
          textStyle: const TextStyle(
            fontFamily: UiType.sans,
            fontFamilyFallback: UiType.bodyFallback,
            fontSize: 13,
            fontWeight: FontWeight.w600,
          ),
        ),
      ),
      cardTheme: CardThemeData(
        color: c.surface,
        surfaceTintColor: Colors.transparent,
        elevation: 0,
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(resolvedTokens.card),
          side: BorderSide(color: c.hairline),
        ),
      ),
      inputDecorationTheme: InputDecorationTheme(
        filled: true,
        fillColor: c.surface,
        contentPadding: EdgeInsets.symmetric(
          horizontal: resolvedTokens.controlPadXMd,
          vertical: 8,
        ),
        border: border,
        enabledBorder: border,
        focusedBorder: border.copyWith(
          borderSide: BorderSide(color: c.accent, width: 2),
        ),
      ),
      dialogTheme: DialogThemeData(
        backgroundColor: c.surface,
        surfaceTintColor: Colors.transparent,
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(resolvedTokens.card),
          side: BorderSide(color: c.hairline),
        ),
      ),
      tooltipTheme: TooltipThemeData(
        waitDuration: resolvedTokens.hintDelay,
        padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
        decoration: BoxDecoration(
          color: c.isDark ? c.surface : c.ink,
          borderRadius: BorderRadius.circular(resolvedTokens.xs),
          border: c.isDark ? Border.all(color: c.hairline) : null,
          boxShadow: UiShadows.sm(c.ink),
        ),
        textStyle: TextStyle(
          fontFamily: UiType.sans,
          fontFamilyFallback: UiType.bodyFallback,
          color: c.isDark ? c.strong : c.onInk,
          fontSize: 12,
          fontWeight: FontWeight.w500,
        ),
      ),
    );
  }

  /// IntoChat (Warm Ink & Paper) theme.
  static ThemeData intochat(
    Brightness brightness, {
    UiDensity density = UiDensity.comfortable,
  }) => fromColors(
    brightness == Brightness.dark
        ? UiColors.intochatDark
        : UiColors.intochatLight,
    density: density,
  );

  /// Canonical theme for one of the 7 OS [IcStylePreset] identities.
  static ThemeData forPreset(
    IcStylePreset preset, {
    Brightness brightness = Brightness.dark,
    UiTokens? tokens,
    UiDensity density = UiDensity.comfortable,
  }) => fromColors(
    UiColors.forPreset(preset, dark: brightness == Brightness.dark),
    tokens: tokens,
    density: density,
  );

  static ThemeData baseLight() => fromColors(UiColors.intochatLight);
}

/// Installs the transparent Material surface foundation below MaterialApp.
final class UiThemeScope extends StatelessWidget {
  const UiThemeScope({super.key, required this.child, this.brightness});

  final Widget child;
  final Brightness? brightness;

  @override
  Widget build(BuildContext context) {
    return Material(type: MaterialType.transparency, child: child);
  }
}

/// Inherited controller allowing any desktop button, settings panel, or
/// studio widget to inspect and live-morph the active [UiThemeSeeds] across
/// the entire Desktop OS shell in real time.
class UiThemeSeedsController extends InheritedWidget {
  const UiThemeSeedsController({
    super.key,
    required this.seeds,
    required this.setSeeds,
    required this.resetSeeds,
    required super.child,
  });

  final UiThemeSeeds seeds;
  final ValueChanged<UiThemeSeeds> setSeeds;
  final VoidCallback resetSeeds;

  static UiThemeSeedsController? maybeOf(BuildContext context) =>
      context.dependOnInheritedWidgetOfExactType<UiThemeSeedsController>();

  static UiThemeSeedsController of(BuildContext context) {
    final controller = maybeOf(context);
    assert(
      controller != null,
      'No UiThemeSeedsController found in widget tree.',
    );
    return controller!;
  }

  @override
  bool updateShouldNotify(UiThemeSeedsController oldWidget) =>
      seeds != oldWidget.seeds;
}
