import 'package:flutter/material.dart';

import '../../generated/figcraft_tokens.g.dart';
import '../colors/ui_colors.dart';

/// Text styles for the ambient palette. Colours come from [UiColors.of];
/// families are IntoChat's bundled `Inter` and `InterDisplay` fonts with
/// strict `FontFeature.tabularFigures()` (`tnum`) on metrics, counters,
/// timestamps, table numeric columns, and `neuron://` URIs.
///
/// Consolidated onto the 9 semantic FigCraft roles mapped to [IcFoundation]
/// tokens (`display`, `pageTitle`, `heading`, `sheetTitle`, `cardTitle`,
/// `body`, `help`, `caption`, `groupLabel`), with semantic aliases preserved
/// for existing call sites.
@immutable
final class UiTypeSet {
  const UiTypeSet({
    required this.display,
    required this.pageTitle,
    required this.heading,
    required this.sheetTitle,
    required this.cardTitle,
    required this.body,
    required this.bodyMuted,
    required this.help,
    required this.caption,
    required this.groupLabel,
    required this.metric,
    required this.meta,
    required this.metaStrong,
    required this.control,
    required this.menuItem,
    required this.rowTitle,
  });

  /// 40/700 InterDisplay (`IcFoundation.typeDisplayNum`).
  final TextStyle display;

  /// 30/600 InterDisplay (`IcFoundation.typePageTitle`).
  final TextStyle pageTitle;

  /// 28/600 InterDisplay (`IcFoundation.typeHeroTitle`).
  final TextStyle heading;

  /// 20/600 InterDisplay (`IcFoundation.typeSheetTitle`).
  final TextStyle sheetTitle;

  /// 15/600 Inter (`IcFoundation.typeCardTitle`).
  final TextStyle cardTitle;

  /// 14/400 Inter (`IcFoundation.typeBody`).
  final TextStyle body;

  /// 13/400 Inter muted (`IcFoundation.typeCompact`).
  final TextStyle bodyMuted;

  /// 13.5/400 Inter muted (`IcFoundation.typeInput`).
  final TextStyle help;

  /// 12.5/400 Inter (`IcFoundation.typeCaption`).
  final TextStyle caption;

  /// 11.5/700 Inter uppercase (`IcFoundation.typeGroup`).
  final TextStyle groupLabel;

  /// Tabular metric (`IcFoundation.typeApprovalTitle`, w600, tnum).
  final TextStyle metric;

  /// Tabular metadata (`IcFoundation.typeCompact`, muted, tnum).
  final TextStyle meta;

  /// Strong tabular metadata (`IcFoundation.typeLabelSm`, w600, tnum).
  final TextStyle metaStrong;

  /// Interactive control label (`IcFoundation.typeBody`, w600).
  final TextStyle control;

  /// Menu/list item label (`IcFoundation.typeBody`, w500).
  final TextStyle menuItem;

  /// Setting/list row title (`IcFoundation.typeCardTitle`, w600).
  final TextStyle rowTitle;

  // Aliases mapped to the 9 semantic roles.
  TextStyle get title => cardTitle;
  TextStyle get empty => sheetTitle;
  TextStyle get fieldLabel => control;
  TextStyle get menuLabel => groupLabel;
  TextStyle get toast => menuItem;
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

  /// IntoChat display/heading treatment: `InterDisplay`, w600-w700, -0.35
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
    TextStyle role(
      double size,
      Color color, {
      FontWeight weight = FontWeight.w400,
      double? height,
      double? letterSpacing,
      bool head = false,
      bool tnum = false,
    }) {
      final isDisplay = head || (size >= 20 && !tnum);
      final base = TextStyle(
        fontFamily: isDisplay ? display : sans,
        fontFamilyFallback: bodyFallback,
        fontSize: size,
        fontWeight: weight,
        color: color,
        height: height,
        letterSpacing: letterSpacing,
        fontFeatures: tnum ? tabular : null,
      );
      return withWeightAxis(head ? intochatHeading(base) : base);
    }

    return UiTypeSet(
      display: role(
        IcFoundation.typeDisplayNum,
        c.strong,
        weight: FontWeight.w700,
        height: 1.08,
        letterSpacing: -0.5,
        head: true,
        tnum: true,
      ),
      pageTitle: role(
        IcFoundation.typePageTitle,
        c.strong,
        weight: FontWeight.w600,
        height: 1.10,
        letterSpacing: -0.45,
        head: true,
      ),
      heading: role(
        IcFoundation.typeHeroTitle,
        c.strong,
        weight: FontWeight.w600,
        height: 1.15,
        letterSpacing: -0.35,
        head: true,
      ),
      sheetTitle: role(
        IcFoundation.typeSheetTitle,
        c.strong,
        weight: FontWeight.w600,
        height: 1.20,
        letterSpacing: -0.25,
        head: true,
      ),
      cardTitle: role(
        IcFoundation.typeCardTitle,
        c.strong,
        weight: FontWeight.w600,
        height: 1.30,
        letterSpacing: -0.18,
      ),
      body: role(
        IcFoundation.typeBody,
        c.body,
        weight: FontWeight.w400,
        height: 1.45,
        letterSpacing: -0.08,
      ),
      bodyMuted: role(
        IcFoundation.typeCompact,
        c.muted,
        weight: FontWeight.w400,
        height: 1.40,
      ),
      help: role(
        IcFoundation.typeInput,
        c.muted,
        weight: FontWeight.w400,
        height: 1.40,
      ),
      caption: role(
        IcFoundation.typeCaption,
        c.body,
        weight: FontWeight.w400,
        height: 1.40,
      ),
      groupLabel: role(
        IcFoundation.typeGroup,
        c.muted,
        weight: FontWeight.w700,
        height: 1.20,
        letterSpacing: 0.60,
        tnum: true,
      ),
      metric: role(
        IcFoundation.typeApprovalTitle,
        c.strong,
        weight: FontWeight.w600,
        height: 1.30,
        letterSpacing: -0.18,
        tnum: true,
      ),
      meta: role(
        IcFoundation.typeCompact,
        c.muted,
        weight: FontWeight.w400,
        height: 1.40,
        tnum: true,
      ),
      metaStrong: role(
        IcFoundation.typeLabelSm,
        c.strong,
        weight: FontWeight.w600,
        height: 1.25,
        tnum: true,
      ),
      control: role(
        IcFoundation.typeBody,
        c.strong,
        weight: FontWeight.w600,
        height: 1.35,
      ),
      menuItem: role(
        IcFoundation.typeBody,
        c.body,
        weight: FontWeight.w500,
        height: 1.35,
      ),
      rowTitle: role(
        IcFoundation.typeCardTitle,
        c.strong,
        weight: FontWeight.w600,
        height: 1.35,
      ),
    );
  }

  static const monoFamily = sans;
  static const bodyFamily = sans;
  static const bodyFallback = ['Segoe UI Variable Text', 'Segoe UI', 'Roboto'];
  static const monoFallback = bodyFallback;
}
