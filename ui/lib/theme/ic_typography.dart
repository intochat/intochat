import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/figcraft_tokens.g.dart' as fc;
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_tokens.dart';

/// Authoritative IntoChat OS V8 Typography (Page 02 · Variable Voices & 16 IcText/* Styles).
/// 4 voices: Newsreader (editorial), Plus Jakarta Sans (display/titles), Inter (UI), JetBrains Mono (code/keycaps).
@immutable
final class IcTypography {
  const IcTypography({
    required this.caption,
    required this.captionStrong,
    required this.overline,
    required this.body,
    required this.bodyStrong,
    required this.bodyLarge,
    required this.bodyLargeStrong,
    required this.subtitle,
    required this.title,
    required this.titleLarge,
    required this.display,
    required this.editorialTitle,
    required this.editorialBody,
    required this.codeBlock,
    required this.codeInline,
    required this.keyCap,
    required this.bodyMuted,
    required this.controlLabel,
  });

  static const String editorialFamily = fc.IcTypography.fontEditorial;
  static const String displayFamily = fc.IcTypography.fontDisplay;
  static const String uiFamily = fc.IcTypography.fontUi;
  static const String monoFamily = fc.IcTypography.fontMono;

  final TextStyle caption;
  final TextStyle captionStrong;
  final TextStyle overline;
  final TextStyle body;
  final TextStyle bodyStrong;
  final TextStyle bodyLarge;
  final TextStyle bodyLargeStrong;
  final TextStyle subtitle;
  final TextStyle title;
  final TextStyle titleLarge;
  final TextStyle display;
  final TextStyle editorialTitle;
  final TextStyle editorialBody;
  final TextStyle codeBlock;
  final TextStyle codeInline;
  final TextStyle keyCap;
  final TextStyle bodyMuted;
  final TextStyle controlLabel;

  // Backwards-compatible aliases
  TextStyle get h1 => title;
  TextStyle get h2 => subtitle;
  TextStyle get h3 => bodyStrong;
  TextStyle get code => codeBlock;
  TextStyle get codeSmall => codeInline;
  TextStyle get mono => codeBlock;
  TextStyle get monoSmall => codeInline;

  TextStyle forRole(String? role) => switch (role?.trim().toLowerCase()) {
    'caption' => caption,
    'captionstrong' || 'caption-strong' => captionStrong,
    'overline' || 'group' => overline,
    'bodystrong' || 'body-strong' => bodyStrong,
    'bodylarge' || 'body-large' => bodyLarge,
    'bodylargestrong' || 'body-large-strong' => bodyLargeStrong,
    'subtitle' => subtitle,
    'title' => title,
    'titlelarge' || 'title-large' => titleLarge,
    'display' => display,
    'editorialtitle' || 'editorial-title' => editorialTitle,
    'editorialbody' || 'editorial-body' => editorialBody,
    'codeblock' || 'code-block' => codeBlock,
    'codeinline' || 'code-inline' => codeInline,
    'keycap' || 'key-cap' => keyCap,
    _ => body,
  };

  factory IcTypography.forPalette(
    IcPalette colors, {
    IcDensityMode density = IcDensityMode.comfortable,
  }) {
    final compact = density == IcDensityMode.compact;
    final spacious = density == IcDensityMode.spacious;

    double pick(double def, double cmp, double comf) =>
        compact ? cmp : (spacious ? comf : def);

    final sCaption = pick(
      fc.IcTypography.sizeCaption,
      fc.IcTypographyCompact.sizeCaption,
      fc.IcTypographyComfortable.sizeCaption,
    );
    final lCaption = pick(
      fc.IcTypography.lhCaption,
      fc.IcTypographyCompact.lhCaption,
      fc.IcTypographyComfortable.lhCaption,
    );
    final sOverline = pick(
      fc.IcTypography.sizeOverline,
      fc.IcTypographyCompact.sizeOverline,
      fc.IcTypographyComfortable.sizeOverline,
    );
    final lOverline = pick(
      fc.IcTypography.lhOverline,
      fc.IcTypographyCompact.lhOverline,
      fc.IcTypographyComfortable.lhOverline,
    );
    final sBody = pick(
      fc.IcTypography.sizeBody,
      fc.IcTypographyCompact.sizeBody,
      fc.IcTypographyComfortable.sizeBody,
    );
    final lBody = pick(
      fc.IcTypography.lhBody,
      fc.IcTypographyCompact.lhBody,
      fc.IcTypographyComfortable.lhBody,
    );
    final sBodyLg = pick(
      fc.IcTypography.sizeBodyLarge,
      fc.IcTypographyCompact.sizeBodyLarge,
      fc.IcTypographyComfortable.sizeBodyLarge,
    );
    final lBodyLg = pick(
      fc.IcTypography.lhBodyLarge,
      fc.IcTypographyCompact.lhBodyLarge,
      fc.IcTypographyComfortable.lhBodyLarge,
    );
    final sSub = pick(
      fc.IcTypography.sizeSubtitle,
      fc.IcTypographyCompact.sizeSubtitle,
      fc.IcTypographyComfortable.sizeSubtitle,
    );
    final lSub = pick(
      fc.IcTypography.lhSubtitle,
      fc.IcTypographyCompact.lhSubtitle,
      fc.IcTypographyComfortable.lhSubtitle,
    );
    final sTitle = pick(
      fc.IcTypography.sizeTitle,
      fc.IcTypographyCompact.sizeTitle,
      fc.IcTypographyComfortable.sizeTitle,
    );
    final lTitle = pick(
      fc.IcTypography.lhTitle,
      fc.IcTypographyCompact.lhTitle,
      fc.IcTypographyComfortable.lhTitle,
    );
    final sTitleLg = pick(
      fc.IcTypography.sizeTitleLarge,
      fc.IcTypographyCompact.sizeTitleLarge,
      fc.IcTypographyComfortable.sizeTitleLarge,
    );
    final lTitleLg = pick(
      fc.IcTypography.lhTitleLarge,
      fc.IcTypographyCompact.lhTitleLarge,
      fc.IcTypographyComfortable.lhTitleLarge,
    );
    final sDisplay = pick(
      fc.IcTypography.sizeDisplay,
      fc.IcTypographyCompact.sizeDisplay,
      fc.IcTypographyComfortable.sizeDisplay,
    );
    final lDisplay = pick(
      fc.IcTypography.lhDisplay,
      fc.IcTypographyCompact.lhDisplay,
      fc.IcTypographyComfortable.lhDisplay,
    );
    final sEdBody = pick(
      fc.IcTypography.sizeEditorialBody,
      fc.IcTypographyCompact.sizeEditorialBody,
      fc.IcTypographyComfortable.sizeEditorialBody,
    );
    final lEdBody = pick(
      fc.IcTypography.lhEditorialBody,
      fc.IcTypographyCompact.lhEditorialBody,
      fc.IcTypographyComfortable.lhEditorialBody,
    );
    final sCode = pick(
      fc.IcTypography.sizeCodeBlock,
      fc.IcTypographyCompact.sizeCodeBlock,
      fc.IcTypographyComfortable.sizeCodeBlock,
    );
    final lCode = pick(
      fc.IcTypography.lhCodeBlock,
      fc.IcTypographyCompact.lhCodeBlock,
      fc.IcTypographyComfortable.lhCodeBlock,
    );
    final sCodeIn = pick(
      fc.IcTypography.sizeCodeInline,
      fc.IcTypographyCompact.sizeCodeInline,
      fc.IcTypographyComfortable.sizeCodeInline,
    );
    final lCodeIn = pick(
      fc.IcTypography.lhCodeInline,
      fc.IcTypographyCompact.lhCodeInline,
      fc.IcTypographyComfortable.lhCodeInline,
    );
    final sKeyCap = pick(
      fc.IcTypography.sizeKeyCap,
      fc.IcTypographyCompact.sizeKeyCap,
      fc.IcTypographyComfortable.sizeKeyCap,
    );
    final lKeyCap = pick(
      fc.IcTypography.lhKeyCap,
      fc.IcTypographyCompact.lhKeyCap,
      fc.IcTypographyComfortable.lhKeyCap,
    );

    return IcTypography(
      caption: TextStyle(
        fontFamily: uiFamily,
        fontSize: sCaption,
        height: lCaption / sCaption,
        fontWeight: FontWeight.w400,
        color: colors.inkMuted,
      ),
      captionStrong: TextStyle(
        fontFamily: uiFamily,
        fontSize: sCaption,
        height: lCaption / sCaption,
        fontWeight: FontWeight.w600,
        color: colors.ink,
      ),
      overline: TextStyle(
        fontFamily: monoFamily,
        fontSize: sOverline,
        height: lOverline / sOverline,
        letterSpacing: 0.8,
        fontWeight: FontWeight.w500,
        color: colors.inkMuted,
      ),
      body: TextStyle(
        fontFamily: uiFamily,
        fontSize: sBody,
        height: lBody / sBody,
        fontWeight: FontWeight.w400,
        color: colors.ink,
      ),
      bodyStrong: TextStyle(
        fontFamily: displayFamily,
        fontSize: sBody,
        height: lBody / sBody,
        fontWeight: FontWeight.w600,
        color: colors.ink,
      ),
      bodyLarge: TextStyle(
        fontFamily: uiFamily,
        fontSize: sBodyLg,
        height: lBodyLg / sBodyLg,
        fontWeight: FontWeight.w400,
        color: colors.ink,
      ),
      bodyLargeStrong: TextStyle(
        fontFamily: displayFamily,
        fontSize: sBodyLg,
        height: lBodyLg / sBodyLg,
        fontWeight: FontWeight.w600,
        color: colors.ink,
      ),
      subtitle: TextStyle(
        fontFamily: displayFamily,
        fontSize: sSub,
        height: lSub / sSub,
        letterSpacing: -0.2,
        fontWeight: FontWeight.w600,
        color: colors.ink,
      ),
      title: TextStyle(
        fontFamily: displayFamily,
        fontSize: sTitle,
        height: lTitle / sTitle,
        letterSpacing: -0.4,
        fontWeight: FontWeight.w700,
        color: colors.ink,
      ),
      titleLarge: TextStyle(
        fontFamily: displayFamily,
        fontSize: sTitleLg,
        height: lTitleLg / sTitleLg,
        letterSpacing: -0.6,
        fontWeight: FontWeight.w700,
        color: colors.ink,
      ),
      display: TextStyle(
        fontFamily: displayFamily,
        fontSize: sDisplay,
        height: lDisplay / sDisplay,
        letterSpacing: -1.0,
        fontWeight: FontWeight.w700,
        fontFeatures: const [FontFeature.tabularFigures()],
        color: colors.ink,
      ),
      editorialTitle: TextStyle(
        fontFamily: editorialFamily,
        fontSize: sTitle,
        height: lTitle / sTitle,
        letterSpacing: -0.3,
        fontWeight: FontWeight.w500,
        color: colors.ink,
      ),
      editorialBody: TextStyle(
        fontFamily: editorialFamily,
        fontSize: sEdBody,
        height: lEdBody / sEdBody,
        fontWeight: FontWeight.w400,
        color: colors.ink,
      ),
      codeBlock: TextStyle(
        fontFamily: monoFamily,
        fontSize: sCode,
        height: lCode / sCode,
        fontWeight: FontWeight.w400,
        fontFeatures: const [FontFeature.tabularFigures()],
        color: colors.ink,
      ),
      codeInline: TextStyle(
        fontFamily: monoFamily,
        fontSize: sCodeIn,
        height: lCodeIn / sCodeIn,
        fontWeight: FontWeight.w500,
        fontFeatures: const [FontFeature.tabularFigures()],
        color: colors.ink,
      ),
      keyCap: TextStyle(
        fontFamily: monoFamily,
        fontSize: sKeyCap,
        height: lKeyCap / sKeyCap,
        letterSpacing: 0.2,
        fontWeight: FontWeight.w600,
        color: colors.inkMuted,
      ),
      bodyMuted: TextStyle(
        fontFamily: uiFamily,
        fontSize: sBody - 1,
        height: lBody / sBody,
        fontWeight: FontWeight.w400,
        color: colors.inkMuted,
      ),
      controlLabel: TextStyle(
        fontFamily: uiFamily,
        fontSize: sBody - 1,
        height: 1.25,
        fontWeight: FontWeight.w500,
        color: colors.ink,
      ),
    );
  }
}
