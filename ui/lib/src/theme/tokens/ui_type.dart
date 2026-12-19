import 'package:flutter/material.dart';

import '../../generated/figcraft_tokens.g.dart';
import '../colors/ui_colors.dart';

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

  final TextStyle display;

  final TextStyle pageTitle;

  final TextStyle heading;

  final TextStyle sheetTitle;

  final TextStyle cardTitle;

  final TextStyle body;

  final TextStyle bodyMuted;

  final TextStyle help;

  final TextStyle caption;

  final TextStyle groupLabel;

  final TextStyle metric;

  final TextStyle meta;

  final TextStyle metaStrong;

  final TextStyle control;

  final TextStyle menuItem;

  final TextStyle rowTitle;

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

  static const sans = sansFamily;
  static const display = displayFamily;
  static const mono = intochatMonoFamily;

  static const tabular = [FontFeature.tabularFigures()];

  static TextStyle intochatHeading(TextStyle style) => style.copyWith(
    fontFamily: display,
    fontWeight: style.fontWeight ?? FontWeight.w600,
    letterSpacing: style.letterSpacing ?? -0.35,
    height: style.height ?? 1.15,
  );

  static TextStyle withWeightAxis(TextStyle style) => style.copyWith(
    fontVariations: [
      FontVariation(
        'wght',
        (style.fontWeight ?? FontWeight.w400).value.toDouble(),
      ),
    ],
  );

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
