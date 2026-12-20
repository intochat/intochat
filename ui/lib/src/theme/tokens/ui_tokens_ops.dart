part of 'ui_tokens.dart';

extension _UiTokensOps on UiTokens {
  UiTokens _lerp(UiTokens? other, double t) {
    if (other == null) return this;
    if (t == 0.0) return this;
    if (t == 1.0) return other;
    return UiTokens(
      p2: lerpDouble(p2, other.p2, t)!,
      p4: lerpDouble(p4, other.p4, t)!,
      p6: lerpDouble(p6, other.p6, t)!,
      p8: lerpDouble(p8, other.p8, t)!,
      p10: lerpDouble(p10, other.p10, t)!,
      p12: lerpDouble(p12, other.p12, t)!,
      p14: lerpDouble(p14, other.p14, t)!,
      p16: lerpDouble(p16, other.p16, t)!,
      p18: lerpDouble(p18, other.p18, t)!,
      p20: lerpDouble(p20, other.p20, t)!,
      p24: lerpDouble(p24, other.p24, t)!,
      p28: lerpDouble(p28, other.p28, t)!,
      p32: lerpDouble(p32, other.p32, t)!,
      p40: lerpDouble(p40, other.p40, t)!,
      p48: lerpDouble(p48, other.p48, t)!,
      p56: lerpDouble(p56, other.p56, t)!,
      spaceSmall: lerpDouble(spaceSmall, other.spaceSmall, t)!,
      spaceMedium: lerpDouble(spaceMedium, other.spaceMedium, t)!,
      spaceLarge: lerpDouble(spaceLarge, other.spaceLarge, t)!,
      bar: lerpDouble(bar, other.bar, t)!,
      xs: lerpDouble(xs, other.xs, t)!,
      sm: lerpDouble(sm, other.sm, t)!,
      button: lerpDouble(button, other.button, t)!,
      input: lerpDouble(input, other.input, t)!,
      card: lerpDouble(card, other.card, t)!,
      window: lerpDouble(this.window, other.window, t)!,
      panel: lerpDouble(panel, other.panel, t)!,
      bubble: lerpDouble(bubble, other.bubble, t)!,
      pill: lerpDouble(pill, other.pill, t)!,
      controlRadius: lerpDouble(controlRadius, other.controlRadius, t)!,
      surfaceRadius: lerpDouble(surfaceRadius, other.surfaceRadius, t)!,
      radiusSmall: lerpDouble(radiusSmall, other.radiusSmall, t)!,
      fieldRadius: lerpDouble(fieldRadius, other.fieldRadius, t)!,
      panelRadius: lerpDouble(panelRadius, other.panelRadius, t)!,
      modalRadius: lerpDouble(modalRadius, other.modalRadius, t)!,
      buttonHeight: lerpDouble(buttonHeight, other.buttonHeight, t)!,
      buttonSmallHeight: lerpDouble(
        buttonSmallHeight,
        other.buttonSmallHeight,
        t,
      )!,
      buttonLargeHeight: lerpDouble(
        buttonLargeHeight,
        other.buttonLargeHeight,
        t,
      )!,
      iconButtonSize: lerpDouble(iconButtonSize, other.iconButtonSize, t)!,
      iconButtonSmallSize: lerpDouble(
        iconButtonSmallSize,
        other.iconButtonSmallSize,
        t,
      )!,
      inputHeight: lerpDouble(inputHeight, other.inputHeight, t)!,
      titleBarHeight: lerpDouble(titleBarHeight, other.titleBarHeight, t)!,
      osBarHeight: lerpDouble(osBarHeight, other.osBarHeight, t)!,
      osBarBtnHeight: lerpDouble(osBarBtnHeight, other.osBarBtnHeight, t)!,
      osDockSlot: lerpDouble(osDockSlot, other.osDockSlot, t)!,
      osDockIcon: lerpDouble(osDockIcon, other.osDockIcon, t)!,
      windowFocusBorder: lerpDouble(
        windowFocusBorder,
        other.windowFocusBorder,
        t,
      )!,
      windowBlurBorder: lerpDouble(
        windowBlurBorder,
        other.windowBlurBorder,
        t,
      )!,
      windowFocusHaloAlpha: lerpDouble(
        windowFocusHaloAlpha,
        other.windowFocusHaloAlpha,
        t,
      )!,
      windowInactiveDim: lerpDouble(
        windowInactiveDim,
        other.windowInactiveDim,
        t,
      )!,
      rowHeight: lerpDouble(rowHeight, other.rowHeight, t)!,
      rowTableHeight: lerpDouble(rowTableHeight, other.rowTableHeight, t)!,
      controlPadXSm: lerpDouble(controlPadXSm, other.controlPadXSm, t)!,
      controlPadXMd: lerpDouble(controlPadXMd, other.controlPadXMd, t)!,
      cardPad: lerpDouble(cardPad, other.cardPad, t)!,
      sheetPad: lerpDouble(sheetPad, other.sheetPad, t)!,
      tagPillHeight: lerpDouble(tagPillHeight, other.tagPillHeight, t)!,
      ease: t < 0.5 ? ease : other.ease,
      spring: t < 0.5 ? spring : other.spring,
      fast: Duration(
        microseconds: lerpDouble(
          fast.inMicroseconds,
          other.fast.inMicroseconds,
          t,
        )!.round(),
      ),
      base: Duration(
        microseconds: lerpDouble(
          base.inMicroseconds,
          other.base.inMicroseconds,
          t,
        )!.round(),
      ),
      slow: Duration(
        microseconds: lerpDouble(
          slow.inMicroseconds,
          other.slow.inMicroseconds,
          t,
        )!.round(),
      ),
      quick: Duration(
        microseconds: lerpDouble(
          quick.inMicroseconds,
          other.quick.inMicroseconds,
          t,
        )!.round(),
      ),
      standard: Duration(
        microseconds: lerpDouble(
          standard.inMicroseconds,
          other.standard.inMicroseconds,
          t,
        )!.round(),
      ),
      motionMorph: Duration(
        microseconds: lerpDouble(
          motionMorph.inMicroseconds,
          other.motionMorph.inMicroseconds,
          t,
        )!.round(),
      ),
    );
  }

  bool _equals(Object other) =>
      identical(this, other) ||
      other is UiTokens &&
          other.p2 == p2 &&
          other.p4 == p4 &&
          other.p6 == p6 &&
          other.p8 == p8 &&
          other.p10 == p10 &&
          other.p12 == p12 &&
          other.p14 == p14 &&
          other.p16 == p16 &&
          other.p18 == p18 &&
          other.p20 == p20 &&
          other.p24 == p24 &&
          other.p28 == p28 &&
          other.p32 == p32 &&
          other.p40 == p40 &&
          other.p48 == p48 &&
          other.p56 == p56 &&
          other.spaceSmall == spaceSmall &&
          other.spaceMedium == spaceMedium &&
          other.spaceLarge == spaceLarge &&
          other.bar == bar &&
          other.xs == xs &&
          other.sm == sm &&
          other.button == button &&
          other.input == input &&
          other.card == card &&
          other.window == this.window &&
          other.panel == panel &&
          other.bubble == bubble &&
          other.pill == pill &&
          other.controlRadius == controlRadius &&
          other.surfaceRadius == surfaceRadius &&
          other.radiusSmall == radiusSmall &&
          other.fieldRadius == fieldRadius &&
          other.panelRadius == panelRadius &&
          other.modalRadius == modalRadius &&
          other.buttonHeight == buttonHeight &&
          other.buttonSmallHeight == buttonSmallHeight &&
          other.buttonLargeHeight == buttonLargeHeight &&
          other.iconButtonSize == iconButtonSize &&
          other.iconButtonSmallSize == iconButtonSmallSize &&
          other.inputHeight == inputHeight &&
          other.titleBarHeight == titleBarHeight &&
          other.osBarHeight == osBarHeight &&
          other.osBarBtnHeight == osBarBtnHeight &&
          other.osDockSlot == osDockSlot &&
          other.osDockIcon == osDockIcon &&
          other.windowFocusBorder == windowFocusBorder &&
          other.windowBlurBorder == windowBlurBorder &&
          other.windowFocusHaloAlpha == windowFocusHaloAlpha &&
          other.windowInactiveDim == windowInactiveDim &&
          other.rowHeight == rowHeight &&
          other.rowTableHeight == rowTableHeight &&
          other.controlPadXSm == controlPadXSm &&
          other.controlPadXMd == controlPadXMd &&
          other.cardPad == cardPad &&
          other.sheetPad == sheetPad &&
          other.tagPillHeight == tagPillHeight &&
          other.ease == ease &&
          other.spring == spring &&
          other.fast == fast &&
          other.base == base &&
          other.slow == slow &&
          other.quick == quick &&
          other.standard == standard &&
          other.spinner == spinner &&
          other.pulse == pulse &&
          other.skeleton == skeleton &&
          other.typing == typing &&
          other.hintDelay == hintDelay &&
          other.motionMorph == motionMorph;

  int get _hash => Object.hashAll([
    p2,
    p4,
    p6,
    p8,
    p10,
    p12,
    p14,
    p16,
    p18,
    p20,
    p24,
    p28,
    p32,
    p40,
    p48,
    p56,
    spaceSmall,
    spaceMedium,
    spaceLarge,
    bar,
    xs,
    sm,
    button,
    input,
    card,
    this.window,
    panel,
    bubble,
    pill,
    controlRadius,
    surfaceRadius,
    radiusSmall,
    fieldRadius,
    panelRadius,
    modalRadius,
    buttonHeight,
    buttonSmallHeight,
    buttonLargeHeight,
    iconButtonSize,
    iconButtonSmallSize,
    inputHeight,
    titleBarHeight,
    osBarHeight,
    osBarBtnHeight,
    osDockSlot,
    osDockIcon,
    windowFocusBorder,
    windowBlurBorder,
    windowFocusHaloAlpha,
    windowInactiveDim,
    rowHeight,
    rowTableHeight,
    controlPadXSm,
    controlPadXMd,
    cardPad,
    sheetPad,
    tagPillHeight,
    ease,
    spring,
    fast,
    base,
    slow,
    quick,
    standard,
    spinner,
    pulse,
    skeleton,
    typing,
    hintDelay,
    motionMorph,
  ]);
}
