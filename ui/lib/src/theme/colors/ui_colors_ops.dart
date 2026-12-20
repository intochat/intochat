part of 'ui_colors.dart';

extension _UiColorsOps on UiColors {
  UiColors _lerp(ThemeExtension<UiColors>? other, double t) {
    if (other is! UiColors) return this;
    Color c(Color a, Color b) => Color.lerp(a, b, t)!;
    return UiColors(
      preset: t < 0.5 ? preset : other.preset,
      page: c(page, other.page),
      elevated: c(elevated, other.elevated),
      surface: c(surface, other.surface),
      recessed: c(recessed, other.recessed),
      ink: c(ink, other.ink),
      strong: c(strong, other.strong),
      body: c(body, other.body),
      muted: c(muted, other.muted),
      subtle: c(subtle, other.subtle),
      onInk: c(onInk, other.onInk),
      accent: c(accent, other.accent),
      accentHover: c(accentHover, other.accentHover),
      accentTint: c(accentTint, other.accentTint),
      accentBorder: c(accentBorder, other.accentBorder),
      onAccent: c(onAccent, other.onAccent),
      accentCopy: c(accentCopy, other.accentCopy),
      accentCopyHover: c(accentCopyHover, other.accentCopyHover),
      focus: c(focus, other.focus),
      done: c(done, other.done),
      doneBg: c(doneBg, other.doneBg),
      working: c(working, other.working),
      workingBg: c(workingBg, other.workingBg),
      error: c(error, other.error),
      errorBg: c(errorBg, other.errorBg),
      hairline: c(hairline, other.hairline),
      borderStrong: c(borderStrong, other.borderStrong),
      inputBorder: c(inputBorder, other.inputBorder),
      userBubble: c(userBubble, other.userBubble),
      userText: c(userText, other.userText),
      assistant: c(assistant, other.assistant),
      assistantText: c(assistantText, other.assistantText),
      assistantBorder: c(assistantBorder, other.assistantBorder),
      menuHover: c(menuHover, other.menuHover),
      blurSigma: lerpDouble(blurSigma, other.blurSigma, t)!,
      windowOpacity: lerpDouble(windowOpacity, other.windowOpacity, t)!,
      surfaceGlass: c(surfaceGlass, other.surfaceGlass),
      surfaceGlassStrong: c(surfaceGlassStrong, other.surfaceGlassStrong),
      specularBorder: c(specularBorder, other.specularBorder),
      chrome: c(chrome, other.chrome),
      chromeBorder: c(chromeBorder, other.chromeBorder),
      titleBarFocused: c(titleBarFocused, other.titleBarFocused),
      titleBarBlurred: c(titleBarBlurred, other.titleBarBlurred),
      ambientGlow: c(ambientGlow, other.ambientGlow),
      secondaryGlow: c(secondaryGlow, other.secondaryGlow),
      chartContext: c(chartContext, other.chartContext),
      idle: c(idle, other.idle),
      needsYou: c(needsYou, other.needsYou),
      needsYouBg: c(needsYouBg, other.needsYouBg),
      hoverOverlay: c(hoverOverlay, other.hoverOverlay),
      windowFocusHalo: c(windowFocusHalo, other.windowFocusHalo),
      accentOnInk: c(accentOnInk, other.accentOnInk),
      barHoverOverlay: c(barHoverOverlay, other.barHoverOverlay),
    );
  }


  bool _equals(Object other) =>
      other is UiColors &&
      other.preset == preset &&
      other.page == page &&
      other.elevated == elevated &&
      other.surface == surface &&
      other.recessed == recessed &&
      other.ink == ink &&
      other.strong == strong &&
      other.body == body &&
      other.muted == muted &&
      other.subtle == subtle &&
      other.onInk == onInk &&
      other.accent == accent &&
      other.accentHover == accentHover &&
      other.accentTint == accentTint &&
      other.accentBorder == accentBorder &&
      other.onAccent == onAccent &&
      other.accentCopy == accentCopy &&
      other.accentCopyHover == accentCopyHover &&
      other.focus == focus &&
      other.done == done &&
      other.doneBg == doneBg &&
      other.working == working &&
      other.workingBg == workingBg &&
      other.error == error &&
      other.errorBg == errorBg &&
      other.hairline == hairline &&
      other.borderStrong == borderStrong &&
      other.inputBorder == inputBorder &&
      other.userBubble == userBubble &&
      other.userText == userText &&
      other.assistant == assistant &&
      other.assistantText == assistantText &&
      other.assistantBorder == assistantBorder &&
      other.menuHover == menuHover &&
      other.blurSigma == blurSigma &&
      other.windowOpacity == windowOpacity &&
      other.surfaceGlass == surfaceGlass &&
      other.surfaceGlassStrong == surfaceGlassStrong &&
      other.specularBorder == specularBorder &&
      other.chrome == chrome &&
      other.chromeBorder == chromeBorder &&
      other.titleBarFocused == titleBarFocused &&
      other.titleBarBlurred == titleBarBlurred &&
      other.ambientGlow == ambientGlow &&
      other.secondaryGlow == secondaryGlow &&
      other.chartContext == chartContext;


  int get _hash => Object.hashAll([
    preset,
    page,
    elevated,
    surface,
    recessed,
    ink,
    strong,
    body,
    muted,
    subtle,
    onInk,
    accent,
    accentHover,
    accentTint,
    accentBorder,
    onAccent,
    accentCopy,
    accentCopyHover,
    focus,
    done,
    doneBg,
    working,
    workingBg,
    error,
    errorBg,
    hairline,
    borderStrong,
    inputBorder,
    userBubble,
    userText,
    assistant,
    assistantText,
    assistantBorder,
    menuHover,
    blurSigma,
    windowOpacity,
    surfaceGlass,
    surfaceGlassStrong,
    specularBorder,
    chrome,
    chromeBorder,
    titleBarFocused,
    titleBarBlurred,
    ambientGlow,
    secondaryGlow,
    chartContext,
  ]);
}
