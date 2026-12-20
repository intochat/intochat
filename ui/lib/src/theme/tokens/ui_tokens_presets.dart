part of 'ui_tokens.dart';

abstract final class _UiTokensPresets {
  static const compact = UiTokens(
    spaceSmall: 7,
    spaceMedium: 13,
    spaceLarge: 20,
    buttonSmallHeight: IcDensityCompact.controlHeightSm,
    buttonHeight: IcDensityCompact.controlHeightMd,
    buttonLargeHeight: IcDensityCompact.controlHeightLg,
    iconButtonSize: IcDensityCompact.controlIconBtn,
    iconButtonSmallSize: IcDensityCompact.controlIconBtnSm,
    inputHeight: IcDensityCompact.controlHeightMd,
    rowHeight: IcDensityCompact.rowHeight,
    rowTableHeight: IcDensityCompact.rowTableHeight,
    controlPadXSm: IcDensityCompact.controlPadXSm,
    controlPadXMd: IcDensityCompact.controlPadXMd,
    cardPad: IcDensityCompact.cardPad,
    sheetPad: IcDensityCompact.sheetPad,
  );

  static const comfortable = defaults;

  static const spacious = UiTokens(
    spaceSmall: 9,
    spaceMedium: 19,
    spaceLarge: 28,
    buttonSmallHeight: IcDensitySpacious.controlHeightSm,
    buttonHeight: IcDensitySpacious.controlHeightMd,
    buttonLargeHeight: IcDensitySpacious.controlHeightLg,
    iconButtonSize: IcDensitySpacious.controlIconBtn,
    iconButtonSmallSize: IcDensitySpacious.controlIconBtnSm,
    inputHeight: IcDensitySpacious.controlHeightMd,
    rowHeight: IcDensitySpacious.rowHeight,
    rowTableHeight: IcDensitySpacious.rowTableHeight,
    controlPadXSm: IcDensitySpacious.controlPadXSm,
    controlPadXMd: IcDensitySpacious.controlPadXMd,
    cardPad: IcDensitySpacious.cardPad,
    sheetPad: IcDensitySpacious.sheetPad,
  );

}

abstract final class UiRadius {
  static const xs = 6.0;
  static const sm = 8.0;
  static const button = 10.0;
  static const input = 12.0;
  static const card = 14.0;
  static const panel = 20.0;
  static const bubble = 18.0;
  static const pill = 999.0;
}

abstract final class UiMotionTokens {
  static const ease = Cubic(0.2, 0.8, 0.2, 1);
  static const spring = Cubic(0.16, 1.0, 0.3, 1.0);
  static const fast = Duration(milliseconds: 120);
  static const base = Duration(milliseconds: 200);
  static const slow = Duration(milliseconds: 340);
}
