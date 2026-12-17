import 'package:flutter/material.dart';

import '../colors/ui_colors.dart';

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

  /// IntoChat display/heading treatment: `InterDisplay`, w600–w700, -0.35
  /// letter-spacing, 1.15 line height (`>= 20px`).
  static TextStyle intochatHeading(TextStyle style) => style.copyWith(
    fontFamily: display,
    fontWeight: style.fontWeight ?? FontWeight.w600,
    letterSpacing: style.letterSpacing ?? -0.35,
    height: style.height ?? 1.15,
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
  fontSize: 36,
  fontWeight: FontWeight.w600,
  letterSpacing: -0.45,
  height: 1.10,
  color: UiColors.intochatDark.strong,
);

final _help = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 13,
  fontWeight: FontWeight.w400,
  height: 1.40,
  color: UiColors.intochatDark.muted,
);

final _title = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 16,
  fontWeight: FontWeight.w600,
  letterSpacing: -0.18,
  height: 1.30,
  color: UiColors.intochatDark.strong,
);

final _heading = TextStyle(
  fontFamily: UiType.display,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 28,
  fontWeight: FontWeight.w600,
  letterSpacing: -0.35,
  height: 1.15,
  color: UiColors.intochatDark.strong,
);

final _cardTitle = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 16,
  fontWeight: FontWeight.w600,
  letterSpacing: -0.18,
  height: 1.30,
  color: UiColors.intochatDark.strong,
);

final _metric = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 16,
  fontWeight: FontWeight.w600,
  letterSpacing: -0.18,
  height: 1.30,
  fontFeatures: UiType.tabular,
  color: UiColors.intochatDark.strong,
);

final _body = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 15,
  fontWeight: FontWeight.w400,
  letterSpacing: -0.10,
  height: 1.47,
  color: UiColors.intochatDark.body,
);

final _bodyMuted = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 13,
  fontWeight: FontWeight.w400,
  height: 1.40,
  color: UiColors.intochatDark.muted,
);

final _meta = TextStyle(
  fontFamily: UiType.mono,
  fontFamilyFallback: UiType.monoFallback,
  fontSize: 13,
  fontWeight: FontWeight.w400,
  letterSpacing: 0,
  height: 1.40,
  fontFeatures: UiType.tabular,
  color: UiColors.intochatDark.muted,
);

final _metaStrong = TextStyle(
  fontFamily: UiType.mono,
  fontFamilyFallback: UiType.monoFallback,
  fontSize: 12,
  fontWeight: FontWeight.w600,
  letterSpacing: 0,
  height: 1.25,
  fontFeatures: UiType.tabular,
  color: UiColors.intochatDark.strong,
);

final _empty = TextStyle(
  fontFamily: UiType.display,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 20,
  fontWeight: FontWeight.w600,
  letterSpacing: -0.25,
  height: 1.20,
  color: UiColors.intochatDark.strong,
);

final _control = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 14,
  fontWeight: FontWeight.w600,
  height: 1.35,
  color: UiColors.intochatDark.strong,
);

final _fieldLabel = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 14,
  fontWeight: FontWeight.w600,
  height: 1.35,
  color: UiColors.intochatDark.strong,
);

final _menuItem = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 14,
  fontWeight: FontWeight.w500,
  height: 1.35,
  color: UiColors.intochatDark.strong,
);

final _menuLabel = TextStyle(
  fontFamily: UiType.mono,
  fontFamilyFallback: UiType.monoFallback,
  fontSize: 11,
  fontWeight: FontWeight.w700,
  letterSpacing: 0.60,
  height: 1.20,
  fontFeatures: UiType.tabular,
  color: UiColors.intochatDark.strong,
);

final _rowTitle = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 14,
  fontWeight: FontWeight.w500,
  height: 1.35,
  color: UiColors.intochatDark.strong,
);

final _caption = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 13,
  fontWeight: FontWeight.w400,
  height: 1.40,
  color: UiColors.intochatDark.body,
);

final _toast = TextStyle(
  fontFamily: UiType.sans,
  fontFamilyFallback: UiType.bodyFallback,
  fontSize: 14,
  fontWeight: FontWeight.w500,
  height: 1.35,
  color: UiColors.intochatDark.strong,
);
