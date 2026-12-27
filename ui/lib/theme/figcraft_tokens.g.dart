// Variables exported from FigCraft (UI Kit V8 — WarmPaper & WarmInk).

import 'dart:ui';

/// IcFoundation · Base
abstract final class IcFoundation {
  static const double space2 = 2;
  static const double space4 = 4;
  static const double space6 = 6;
  static const double space8 = 8;
  static const double space10 = 10;
  static const double space12 = 12;
  static const double space14 = 14;
  static const double space16 = 16;
  static const double space18 = 18;
  static const double space20 = 20;
  static const double space24 = 24;
  static const double space28 = 28;
  static const double space32 = 32;
  static const double space40 = 40;
  static const double space48 = 48;
  static const double space56 = 56;
  static const double radiusBar = 4;
  static const double radiusXs = 6;
  static const double radiusSm = 8;
  static const double radiusInput = 7;
  static const double radiusButton = 10;
  static const double radiusCard = 14;
  static const double radiusWindow = 16;
  static const double radiusBubble = 18;
  static const double radiusPanel = 20;
  static const double radiusPill = 999;
  static const double cornerSmoothing = 0.6;
  static const double typeMicro = 11;
  static const double typeGroup = 11.5;
  static const double typeLabelSm = 12;
  static const double typeCaption = 12.5;
  static const double typeCompact = 13;
  static const double typeInput = 13.5;
  static const double typeBody = 14;
  static const double typeDocumentBody = 14.5;
  static const double typeCardTitle = 15;
  static const double typeApprovalTitle = 16;
  static const double typePopoverTitle = 17;
  static const double typeSheetTitle = 20;
  static const double typeHeroTitle = 28;
  static const double typePageTitle = 30;
  static const double typeDisplayNum = 40;
  static const double motionFast = 100;
  static const double motionBase = 160;
  static const double motionMorph = 220;
  static const double motionSlow = 260;
  static const double motionReduced = 120;
  static const double motionSpinner = 900;
  static const double motionSkeleton = 1100;
  static const double motionPulse = 1400;
  static const double motionHintDelay = 350;
  static const double blurBar = 16;
  static const double blurChrome = 30;
  static const double osBarHeight = 48;
  static const double osBarBtnHeight = 36;
  static const double osDockSlot = 40;
  static const double osDockIcon = 26;
  static const double osTitleBarHeight = 38;
  static const double windowFocusBorder = 1.5;
  static const double windowBlurBorder = 1;
  static const double windowFocusHaloAlpha = 0.14;
  static const double windowInactiveDim = 0.94;
  static const double radiusShellWindow = 24;
  static const double radiusShellPane = 16;
  static const double radiusCardV81 = 16;
  static const double radiusControlV81 = 10;
  static const double blurPill = 20;
  static const double blurShell = 26;
  static const Color shadowInkLightMd = Color(0x141B1916);
  static const Color shadowInkLightXl = Color(0x291B1916);
  static const Color shadowInkDarkMd = Color(0x3D000000);
  static const Color shadowInkDarkXl = Color(0x66000000);
  static const Color accentPink = Color(0xFFEC4899);
  static const Color contrastWellLight = Color(0xFFFFFFFF);
}

/// IcDensity · Compact
abstract final class IcDensity {
  static const double controlHeightSm = 24;
  static const double controlHeightMd = 26;
  static const double controlHeightLg = 32;
  static const double controlIconBtn = 24;
  static const double controlIconBtnSm = 20;
  static const double rowHeight = 40;
  static const double rowTableHeight = 36;
  static const double controlPadXSm = 8;
  static const double controlPadXMd = 12;
  static const double cardPad = 12;
  static const double sheetPad = 18;
}

/// IcDensity · Comfortable (Default OS · Apple macOS Proportions)
abstract final class IcDensityComfortable {
  static const double controlHeightSm = 26;
  static const double controlHeightMd = 28;
  static const double controlHeightLg = 36;
  static const double controlIconBtn = 28;
  static const double controlIconBtnSm = 24;
  static const double rowHeight = 44;
  static const double rowTableHeight = 42;
  static const double controlPadXSm = 10;
  static const double controlPadXMd = 14;
  static const double cardPad = 16;
  static const double sheetPad = 20;
}

/// IcDensity · Spacious (Touch / Presentation / Accessibility)
abstract final class IcDensitySpacious {
  static const double controlHeightSm = 32;
  static const double controlHeightMd = 36;
  static const double controlHeightLg = 42;
  static const double controlIconBtn = 36;
  static const double controlIconBtnSm = 28;
  static const double rowHeight = 52;
  static const double rowTableHeight = 48;
  static const double controlPadXSm = 12;
  static const double controlPadXMd = 18;
  static const double cardPad = 20;
  static const double sheetPad = 24;
}

/// IcSemantic · WarmPaperLight (V8 Default)
abstract final class IcSemantic {
  static const Color surfacePage = Color(0xFFF4F1EA);
  static const Color surfaceSunk = Color(0xFFFAF8F4);
  static const Color surfaceCard = Color(0xFFFFFFFF);
  static const Color surfaceElevated = Color(0xFFFAF8F4);
  static const Color surfaceInk = Color(0xFF1B1916);
  static const Color surfaceChrome = Color(0xE6FFFFFF);
  static const Color inkStrong = Color(0xFF1B1916);
  static const Color inkBody = Color(0xFF5C564C);
  static const Color inkMuted = Color(0xFF857F74);
  static const Color inkSubtle = Color(0xFF9C968B);
  static const Color inkOnInk = Color(0xFFF5F2EB);
  static const Color inkOnAccent = Color(0xFFFFFFFF);
  static const Color borderHairline = Color(0xFFE2DDD2);
  static const Color borderInput = Color(0xFFCFC8BA);
  static const Color borderStrong = Color(0xFF1B1916);
  static const Color accentPrimary = Color(0xFF2563EB);
  static const Color accentHover = Color(0xFF1D4ED8);
  static const Color accentTint = Color(0xFFE8F0FE);
  static const Color accentRing = Color(0x592563EB);
  static const Color statusDone = Color(0xFF15803D);
  static const Color statusDoneBg = Color(0xFFE2F7EA);
  static const Color statusWorking = Color(0xFFD97706);
  static const Color statusWorkingBg = Color(0xFFFEF3C7);
  static const Color statusError = Color(0xFFDC2626);
  static const Color statusErrorBg = Color(0xFFFEE2E2);
  static const Color surfaceBubbleMine = Color(0xFF1B1916);
  static const Color inkOnBubbleMine = Color(0xFFF5F2EB);
  static const Color scrim = Color(0x661B1916);
  static const Color focusRingInner = Color(0xFFFFFFFF);
  static const Color focusRingOuter = Color(0xFF1F5EFF);
  static const Color surfaceVellum = Color(0xD6F5F1E9);
  static const Color surfaceVellumSidebar = Color(0xCCFAF7F1);
  static const Color surfaceVellumPill = Color(0xE6F5F1E9);
  static const Color borderSpecular = Color(0xFFE4DFD5);
  static const Color borderSpecular2 = Color(0x99FFFFFF);
  static const Color overlayHover = Color(0x0A1B1916);
  static const Color overlaySelected = Color(0x121B1916);
  static const Color statusDestructiveBtn = Color(0xFFE0402F);
  static const Color windowFocusHalo = Color(0x242563EB);
}

/// IcSemantic · WarmInkDark (V8 Dark Default)
abstract final class IcSemanticWarmInkDark {
  static const Color surfacePage = Color(0xFF12100E);
  static const Color surfaceSunk = Color(0xFF0D0B0A);
  static const Color surfaceCard = Color(0xFF1C1915);
  static const Color surfaceElevated = Color(0xFF26221D);
  static const Color surfaceInk = Color(0xFF0D0B0A);
  static const Color surfaceChrome = Color(0xE61C1915);
  static const Color inkStrong = Color(0xFFF5F2EB);
  static const Color inkBody = Color(0xFFB5AEA3);
  static const Color inkMuted = Color(0xFF827B70);
  static const Color inkSubtle = Color(0xFF666057);
  static const Color inkOnInk = Color(0xFFF5F2EB);
  static const Color inkOnAccent = Color(0xFF0B1120);
  static const Color borderHairline = Color(0xFF332E28);
  static const Color borderInput = Color(0xFF4A433B);
  static const Color borderStrong = Color(0xFFF5F2EB);
  static const Color accentPrimary = Color(0xFF60A5FA);
  static const Color accentHover = Color(0xFF3B82F6);
  static const Color accentTint = Color(0x2960A5FA);
  static const Color accentRing = Color(0x7360A5FA);
  static const Color statusDone = Color(0xFF4ADE80);
  static const Color statusDoneBg = Color(0x244ADE80);
  static const Color statusWorking = Color(0xFFFBBF24);
  static const Color statusWorkingBg = Color(0x24FBBF24);
  static const Color statusError = Color(0xFFF87171);
  static const Color statusErrorBg = Color(0x24F87171);
  static const Color surfaceBubbleMine = Color(0xFFF5F2EB);
  static const Color inkOnBubbleMine = Color(0xFF12100E);
  static const Color scrim = Color(0x99000000);
  static const Color focusRingInner = Color(0xFF17140F);
  static const Color focusRingOuter = Color(0xFF4B7DFF);
  static const Color surfaceVellum = Color(0xD41D1914);
  static const Color surfaceVellumSidebar = Color(0xCC252019);
  static const Color surfaceVellumPill = Color(0xE6252019);
  static const Color borderSpecular = Color(0x14FFFFFF);
  static const Color borderSpecular2 = Color(0x1AFFFFFF);
  static const Color overlayHover = Color(0x14F5F2EB);
  static const Color overlaySelected = Color(0x1FF5F2EB);
  static const Color statusDestructiveBtn = Color(0xFFDC2626);
  static const Color windowFocusHalo = Color(0x2460A5FA);
}

/// IcSemantic · NordicSlateDark
abstract final class IcSemanticNordicSlateDark {
  static const Color surfacePage = Color(0xFF0F172A);
  static const Color surfaceSunk = Color(0xFF0B1120);
  static const Color surfaceCard = Color(0xFF1E293B);
  static const Color surfaceElevated = Color(0xFF273549);
  static const Color surfaceInk = Color(0xFF0B1120);
  static const Color surfaceChrome = Color(0xCC1E293B);
  static const Color inkStrong = Color(0xFFF8FAFC);
  static const Color inkBody = Color(0xFFCBD5E1);
  static const Color inkMuted = Color(0xFF94A3B8);
  static const Color inkSubtle = Color(0xFF64748B);
  static const Color inkOnInk = Color(0xFFF8FAFC);
  static const Color inkOnAccent = Color(0xFF082F49);
  static const Color borderHairline = Color(0xFF1E293B);
  static const Color borderInput = Color(0xFF334155);
  static const Color borderStrong = Color(0xFF475569);
  static const Color accentPrimary = Color(0xFF38BDF8);
  static const Color accentHover = Color(0xFF7DD3FC);
  static const Color accentTint = Color(0x2938BDF8);
  static const Color accentRing = Color(0x7338BDF8);
  static const Color statusDone = Color(0xFF4ADE80);
  static const Color statusDoneBg = Color(0x244ADE80);
  static const Color statusWorking = Color(0xFFFBBF24);
  static const Color statusWorkingBg = Color(0x24FBBF24);
  static const Color statusError = Color(0xFFF87171);
  static const Color statusErrorBg = Color(0x24F87171);
  static const Color surfaceBubbleMine = Color(0xFFF8FAFC);
  static const Color inkOnBubbleMine = Color(0xFF0F172A);
  static const Color scrim = Color(0x99000000);
  static const Color focusRingInner = Color(0xFF0F172A);
  static const Color focusRingOuter = Color(0xFF38BDF8);
  static const Color surfaceVellum = Color(0xD40F172A);
  static const Color surfaceVellumSidebar = Color(0xCC1E293B);
  static const Color surfaceVellumPill = Color(0xE61E293B);
  static const Color borderSpecular = Color(0x14FFFFFF);
  static const Color borderSpecular2 = Color(0x1AFFFFFF);
  static const Color overlayHover = Color(0x14F5F2EB);
  static const Color overlaySelected = Color(0x1FF5F2EB);
  static const Color statusDestructiveBtn = Color(0xFFDC2626);
  static const Color windowFocusHalo = Color(0x2438BDF8);
}

/// IcSemantic · NordicSlateLight
abstract final class IcSemanticNordicSlateLight {
  static const Color surfacePage = Color(0xFFF0F4F8);
  static const Color surfaceSunk = Color(0xFFE2E8F0);
  static const Color surfaceCard = Color(0xFFFFFFFF);
  static const Color surfaceElevated = Color(0xFFF8FAFC);
  static const Color surfaceInk = Color(0xFF0F172A);
  static const Color surfaceChrome = Color(0xD9FFFFFF);
  static const Color inkStrong = Color(0xFF0F172A);
  static const Color inkBody = Color(0xFF1E293B);
  static const Color inkMuted = Color(0xFF475569);
  static const Color inkSubtle = Color(0xFF64748B);
  static const Color inkOnInk = Color(0xFFFFFFFF);
  static const Color inkOnAccent = Color(0xFFFFFFFF);
  static const Color borderHairline = Color(0xFFCBD5E1);
  static const Color borderInput = Color(0xFF94A3B8);
  static const Color borderStrong = Color(0xFF0F172A);
  static const Color accentPrimary = Color(0xFF0284C7);
  static const Color accentHover = Color(0xFF0369A1);
  static const Color accentTint = Color(0x1F0284C7);
  static const Color accentRing = Color(0x590284C7);
  static const Color statusDone = Color(0xFF15803D);
  static const Color statusDoneBg = Color(0xFFE2F7EA);
  static const Color statusWorking = Color(0xFFD97706);
  static const Color statusWorkingBg = Color(0xFFFEF3C7);
  static const Color statusError = Color(0xFFDC2626);
  static const Color statusErrorBg = Color(0xFFFEE2E2);
  static const Color surfaceBubbleMine = Color(0xFF0F172A);
  static const Color inkOnBubbleMine = Color(0xFFF8FAFC);
  static const Color scrim = Color(0x660F172A);
  static const Color focusRingInner = Color(0xFFFFFFFF);
  static const Color focusRingOuter = Color(0xFF0284C7);
  static const Color surfaceVellum = Color(0xD6F0F4F8);
  static const Color surfaceVellumSidebar = Color(0xCCFFFFFF);
  static const Color surfaceVellumPill = Color(0xE6F0F4F8);
  static const Color borderSpecular = Color(0xFFE2DDD2);
  static const Color borderSpecular2 = Color(0x99FFFFFF);
  static const Color overlayHover = Color(0x0A1B1916);
  static const Color overlaySelected = Color(0x121B1916);
  static const Color statusDestructiveBtn = Color(0xFFE0402F);
  static const Color windowFocusHalo = Color(0x240284C7);
}

/// IcSemantic · ForestMossDark
abstract final class IcSemanticForestMossDark {
  static const Color surfacePage = Color(0xFF111A14);
  static const Color surfaceSunk = Color(0xFF0B120E);
  static const Color surfaceCard = Color(0xFF1A2920);
  static const Color surfaceElevated = Color(0xFF22362A);
  static const Color surfaceInk = Color(0xFF0B120E);
  static const Color surfaceChrome = Color(0xCC1A2920);
  static const Color inkStrong = Color(0xFFECFDF5);
  static const Color inkBody = Color(0xFF86EFAC);
  static const Color inkMuted = Color(0xFF6B9E7E);
  static const Color inkSubtle = Color(0xFF4B755B);
  static const Color inkOnInk = Color(0xFFECFDF5);
  static const Color inkOnAccent = Color(0xFF052E16);
  static const Color borderHairline = Color(0xFF1F3025);
  static const Color borderInput = Color(0xFF2D4737);
  static const Color borderStrong = Color(0xFF4ADE80);
  static const Color accentPrimary = Color(0xFF4ADE80);
  static const Color accentHover = Color(0xFF22C55E);
  static const Color accentTint = Color(0x264ADE80);
  static const Color accentRing = Color(0x734ADE80);
  static const Color statusDone = Color(0xFF4ADE80);
  static const Color statusDoneBg = Color(0x244ADE80);
  static const Color statusWorking = Color(0xFFFBBF24);
  static const Color statusWorkingBg = Color(0x24FBBF24);
  static const Color statusError = Color(0xFFF87171);
  static const Color statusErrorBg = Color(0x24F87171);
  static const Color surfaceBubbleMine = Color(0xFFECFDF5);
  static const Color inkOnBubbleMine = Color(0xFF111A14);
  static const Color scrim = Color(0x99000000);
  static const Color focusRingInner = Color(0xFF111A14);
  static const Color focusRingOuter = Color(0xFF4ADE80);
  static const Color surfaceVellum = Color(0xD4111A14);
  static const Color surfaceVellumSidebar = Color(0xCC1A2920);
  static const Color surfaceVellumPill = Color(0xE61A2920);
  static const Color borderSpecular = Color(0x14FFFFFF);
  static const Color borderSpecular2 = Color(0x1AFFFFFF);
  static const Color overlayHover = Color(0x14F5F2EB);
  static const Color overlaySelected = Color(0x1FF5F2EB);
  static const Color statusDestructiveBtn = Color(0xFFDC2626);
  static const Color windowFocusHalo = Color(0x244ADE80);
}

/// IcSemantic · ForestMossLight
abstract final class IcSemanticForestMossLight {
  static const Color surfacePage = Color(0xFFF2F7F4);
  static const Color surfaceSunk = Color(0xFFE6EFEA);
  static const Color surfaceCard = Color(0xFFFFFFFF);
  static const Color surfaceElevated = Color(0xFFF7FBF8);
  static const Color surfaceInk = Color(0xFF111A14);
  static const Color surfaceChrome = Color(0xD9FFFFFF);
  static const Color inkStrong = Color(0xFF111A14);
  static const Color inkBody = Color(0xFF243B2C);
  static const Color inkMuted = Color(0xFF4D6B58);
  static const Color inkSubtle = Color(0xFF738F7D);
  static const Color inkOnInk = Color(0xFFFFFFFF);
  static const Color inkOnAccent = Color(0xFFFFFFFF);
  static const Color borderHairline = Color(0xFFCFE2D5);
  static const Color borderInput = Color(0xFFADC9B7);
  static const Color borderStrong = Color(0xFF111A14);
  static const Color accentPrimary = Color(0xFF15803D);
  static const Color accentHover = Color(0xFF166534);
  static const Color accentTint = Color(0x1F15803D);
  static const Color accentRing = Color(0x5915803D);
  static const Color statusDone = Color(0xFF15803D);
  static const Color statusDoneBg = Color(0xFFE2F7EA);
  static const Color statusWorking = Color(0xFFD97706);
  static const Color statusWorkingBg = Color(0xFFFEF3C7);
  static const Color statusError = Color(0xFFDC2626);
  static const Color statusErrorBg = Color(0xFFFEE2E2);
  static const Color surfaceBubbleMine = Color(0xFF111A14);
  static const Color inkOnBubbleMine = Color(0xFFF2F7F4);
  static const Color scrim = Color(0x66111A14);
  static const Color focusRingInner = Color(0xFFFFFFFF);
  static const Color focusRingOuter = Color(0xFF15803D);
  static const Color surfaceVellum = Color(0xD6F2F7F4);
  static const Color surfaceVellumSidebar = Color(0xCCFFFFFF);
  static const Color surfaceVellumPill = Color(0xE6F2F7F4);
  static const Color borderSpecular = Color(0xFFE2DDD2);
  static const Color borderSpecular2 = Color(0x99FFFFFF);
  static const Color overlayHover = Color(0x0A1B1916);
  static const Color overlaySelected = Color(0x121B1916);
  static const Color statusDestructiveBtn = Color(0xFFE0402F);
  static const Color windowFocusHalo = Color(0x2415803D);
}

/// IcSemantic · TerracottaLight
abstract final class IcSemanticTerracottaLight {
  static const Color surfacePage = Color(0xFFFAF3ED);
  static const Color surfaceSunk = Color(0xFFF3E6DA);
  static const Color surfaceCard = Color(0xFFFFFFFF);
  static const Color surfaceElevated = Color(0xFFFDF8F3);
  static const Color surfaceInk = Color(0xFF1C1410);
  static const Color surfaceChrome = Color(0xE6FFFFFF);
  static const Color inkStrong = Color(0xFF1C1410);
  static const Color inkBody = Color(0xFF9A3412);
  static const Color inkMuted = Color(0xFF7C5C49);
  static const Color inkSubtle = Color(0xFFA38573);
  static const Color inkOnInk = Color(0xFFFAF3ED);
  static const Color inkOnAccent = Color(0xFFFFFFFF);
  static const Color borderHairline = Color(0xFFE8D5C4);
  static const Color borderInput = Color(0xFFD4B8A1);
  static const Color borderStrong = Color(0xFF1C1410);
  static const Color accentPrimary = Color(0xFFC2410C);
  static const Color accentHover = Color(0xFF9A3412);
  static const Color accentTint = Color(0x1FC2410C);
  static const Color accentRing = Color(0x59C2410C);
  static const Color statusDone = Color(0xFF15803D);
  static const Color statusDoneBg = Color(0xFFE2F7EA);
  static const Color statusWorking = Color(0xFFD97706);
  static const Color statusWorkingBg = Color(0xFFFEF3C7);
  static const Color statusError = Color(0xFFDC2626);
  static const Color statusErrorBg = Color(0xFFFEE2E2);
  static const Color surfaceBubbleMine = Color(0xFF1C1410);
  static const Color inkOnBubbleMine = Color(0xFFFAF3ED);
  static const Color scrim = Color(0x661C1410);
  static const Color focusRingInner = Color(0xFFFFFFFF);
  static const Color focusRingOuter = Color(0xFFC2410C);
  static const Color surfaceVellum = Color(0xD6FAF3ED);
  static const Color surfaceVellumSidebar = Color(0xCCFFFFFF);
  static const Color surfaceVellumPill = Color(0xE6FAF3ED);
  static const Color borderSpecular = Color(0xFFE2DDD2);
  static const Color borderSpecular2 = Color(0x99FFFFFF);
  static const Color overlayHover = Color(0x0A1B1916);
  static const Color overlaySelected = Color(0x121B1916);
  static const Color statusDestructiveBtn = Color(0xFFE0402F);
  static const Color windowFocusHalo = Color(0x24C2410C);
}

/// IcSemantic · TerracottaDark
abstract final class IcSemanticTerracottaDark {
  static const Color surfacePage = Color(0xFF1C1410);
  static const Color surfaceSunk = Color(0xFF140E0B);
  static const Color surfaceCard = Color(0xFF291D18);
  static const Color surfaceElevated = Color(0xFF352620);
  static const Color surfaceInk = Color(0xFF140E0B);
  static const Color surfaceChrome = Color(0xCC291D18);
  static const Color inkStrong = Color(0xFFFAF3ED);
  static const Color inkBody = Color(0xFFE6D2C3);
  static const Color inkMuted = Color(0xFFB39480);
  static const Color inkSubtle = Color(0xFF826655);
  static const Color inkOnInk = Color(0xFFFAF3ED);
  static const Color inkOnAccent = Color(0xFF1C1410);
  static const Color borderHairline = Color(0xFF3D2B22);
  static const Color borderInput = Color(0xFF543C30);
  static const Color borderStrong = Color(0xFFFAF3ED);
  static const Color accentPrimary = Color(0xFFF97316);
  static const Color accentHover = Color(0xFFFB923C);
  static const Color accentTint = Color(0x29F97316);
  static const Color accentRing = Color(0x73F97316);
  static const Color statusDone = Color(0xFF4ADE80);
  static const Color statusDoneBg = Color(0x244ADE80);
  static const Color statusWorking = Color(0xFFFBBF24);
  static const Color statusWorkingBg = Color(0x24FBBF24);
  static const Color statusError = Color(0xFFF87171);
  static const Color statusErrorBg = Color(0x24F87171);
  static const Color surfaceBubbleMine = Color(0xFFFAF3ED);
  static const Color inkOnBubbleMine = Color(0xFF1C1410);
  static const Color scrim = Color(0x99000000);
  static const Color focusRingInner = Color(0xFF1C1410);
  static const Color focusRingOuter = Color(0xFFF97316);
  static const Color surfaceVellum = Color(0xD41C1410);
  static const Color surfaceVellumSidebar = Color(0xCC291D18);
  static const Color surfaceVellumPill = Color(0xE6291D18);
  static const Color borderSpecular = Color(0x14FFFFFF);
  static const Color borderSpecular2 = Color(0x1AFFFFFF);
  static const Color overlayHover = Color(0x14F5F2EB);
  static const Color overlaySelected = Color(0x1FF5F2EB);
  static const Color statusDestructiveBtn = Color(0xFFDC2626);
  static const Color windowFocusHalo = Color(0x24F97316);
}

/// IcSemantic · AmethystDark
abstract final class IcSemanticAmethystDark {
  static const Color surfacePage = Color(0xFF16121F);
  static const Color surfaceSunk = Color(0xFF0F0C16);
  static const Color surfaceCard = Color(0xFF231D33);
  static const Color surfaceElevated = Color(0xFF2D2542);
  static const Color surfaceInk = Color(0xFF0F0C16);
  static const Color surfaceChrome = Color(0xCC231D33);
  static const Color inkStrong = Color(0xFFF5F3FF);
  static const Color inkBody = Color(0xFFC4B5FD);
  static const Color inkMuted = Color(0xFF9B8EC4);
  static const Color inkSubtle = Color(0xFF6F6394);
  static const Color inkOnInk = Color(0xFFF5F3FF);
  static const Color inkOnAccent = Color(0xFF16121F);
  static const Color borderHairline = Color(0xFF2A223B);
  static const Color borderInput = Color(0xFF3E3357);
  static const Color borderStrong = Color(0xFFA78BFA);
  static const Color accentPrimary = Color(0xFFA78BFA);
  static const Color accentHover = Color(0xFFC4B5FD);
  static const Color accentTint = Color(0x29A78BFA);
  static const Color accentRing = Color(0x73A78BFA);
  static const Color statusDone = Color(0xFF4ADE80);
  static const Color statusDoneBg = Color(0x244ADE80);
  static const Color statusWorking = Color(0xFFFBBF24);
  static const Color statusWorkingBg = Color(0x24FBBF24);
  static const Color statusError = Color(0xFFF87171);
  static const Color statusErrorBg = Color(0x24F87171);
  static const Color surfaceBubbleMine = Color(0xFFF5F3FF);
  static const Color inkOnBubbleMine = Color(0xFF16121F);
  static const Color scrim = Color(0x99000000);
  static const Color focusRingInner = Color(0xFF16121F);
  static const Color focusRingOuter = Color(0xFFA78BFA);
  static const Color surfaceVellum = Color(0xD416121F);
  static const Color surfaceVellumSidebar = Color(0xCC231D33);
  static const Color surfaceVellumPill = Color(0xE6231D33);
  static const Color borderSpecular = Color(0x14FFFFFF);
  static const Color borderSpecular2 = Color(0x1AFFFFFF);
  static const Color overlayHover = Color(0x14F5F2EB);
  static const Color overlaySelected = Color(0x1FF5F2EB);
  static const Color statusDestructiveBtn = Color(0xFFDC2626);
  static const Color windowFocusHalo = Color(0x24A78BFA);
}

/// IcSemantic · AmethystLight
abstract final class IcSemanticAmethystLight {
  static const Color surfacePage = Color(0xFFF6F3FA);
  static const Color surfaceSunk = Color(0xFFECE6F5);
  static const Color surfaceCard = Color(0xFFFFFFFF);
  static const Color surfaceElevated = Color(0xFFFAF8FD);
  static const Color surfaceInk = Color(0xFF16121F);
  static const Color surfaceChrome = Color(0xE6FFFFFF);
  static const Color inkStrong = Color(0xFF16121F);
  static const Color inkBody = Color(0xFF3B2F54);
  static const Color inkMuted = Color(0xFF6B5D85);
  static const Color inkSubtle = Color(0xFF8E81A6);
  static const Color inkOnInk = Color(0xFFFFFFFF);
  static const Color inkOnAccent = Color(0xFFFFFFFF);
  static const Color borderHairline = Color(0xFFE0D7F2);
  static const Color borderInput = Color(0xFFC4B5E3);
  static const Color borderStrong = Color(0xFF16121F);
  static const Color accentPrimary = Color(0xFF7C3AED);
  static const Color accentHover = Color(0xFF6D28D9);
  static const Color accentTint = Color(0x1F7C3AED);
  static const Color accentRing = Color(0x597C3AED);
  static const Color statusDone = Color(0xFF15803D);
  static const Color statusDoneBg = Color(0xFFE2F7EA);
  static const Color statusWorking = Color(0xFFD97706);
  static const Color statusWorkingBg = Color(0xFFFEF3C7);
  static const Color statusError = Color(0xFFDC2626);
  static const Color statusErrorBg = Color(0xFFFEE2E2);
  static const Color surfaceBubbleMine = Color(0xFF16121F);
  static const Color inkOnBubbleMine = Color(0xFFF6F3FA);
  static const Color scrim = Color(0x6616121F);
  static const Color focusRingInner = Color(0xFFFFFFFF);
  static const Color focusRingOuter = Color(0xFF7C3AED);
  static const Color surfaceVellum = Color(0xD6F6F3FA);
  static const Color surfaceVellumSidebar = Color(0xCCFFFFFF);
  static const Color surfaceVellumPill = Color(0xE6F6F3FA);
  static const Color borderSpecular = Color(0xFFE2DDD2);
  static const Color borderSpecular2 = Color(0x99FFFFFF);
  static const Color overlayHover = Color(0x0A1B1916);
  static const Color overlaySelected = Color(0x121B1916);
  static const Color statusDestructiveBtn = Color(0xFFE0402F);
  static const Color windowFocusHalo = Color(0x247C3AED);
}

/// IcSemantic · MonochromeLight
abstract final class IcSemanticMonochromeLight {
  static const Color surfacePage = Color(0xFFFFFFFF);
  static const Color surfaceSunk = Color(0xFFF4F4F5);
  static const Color surfaceCard = Color(0xFFFFFFFF);
  static const Color surfaceElevated = Color(0xFFFAFAFA);
  static const Color surfaceInk = Color(0xFF18181B);
  static const Color surfaceChrome = Color(0xE6FFFFFF);
  static const Color inkStrong = Color(0xFF18181B);
  static const Color inkBody = Color(0xFF3F3F46);
  static const Color inkMuted = Color(0xFF71717A);
  static const Color inkSubtle = Color(0xFFA1A1AA);
  static const Color inkOnInk = Color(0xFFFFFFFF);
  static const Color inkOnAccent = Color(0xFFFFFFFF);
  static const Color borderHairline = Color(0xFFE4E4E7);
  static const Color borderInput = Color(0xFFD4D4D8);
  static const Color borderStrong = Color(0xFF18181B);
  static const Color accentPrimary = Color(0xFF18181B);
  static const Color accentHover = Color(0xFF27272A);
  static const Color accentTint = Color(0x1418181B);
  static const Color accentRing = Color(0x5918181B);
  static const Color statusDone = Color(0xFF15803D);
  static const Color statusDoneBg = Color(0xFFE2F7EA);
  static const Color statusWorking = Color(0xFFD97706);
  static const Color statusWorkingBg = Color(0xFFFEF3C7);
  static const Color statusError = Color(0xFFDC2626);
  static const Color statusErrorBg = Color(0xFFFEE2E2);
  static const Color surfaceBubbleMine = Color(0xFF18181B);
  static const Color inkOnBubbleMine = Color(0xFFFFFFFF);
  static const Color scrim = Color(0x6618181B);
  static const Color focusRingInner = Color(0xFFFFFFFF);
  static const Color focusRingOuter = Color(0xFF18181B);
  static const Color surfaceVellum = Color(0xD6FFFFFF);
  static const Color surfaceVellumSidebar = Color(0xCCFFFFFF);
  static const Color surfaceVellumPill = Color(0xE6FFFFFF);
  static const Color borderSpecular = Color(0xFFE2DDD2);
  static const Color borderSpecular2 = Color(0x99FFFFFF);
  static const Color overlayHover = Color(0x0A1B1916);
  static const Color overlaySelected = Color(0x121B1916);
  static const Color statusDestructiveBtn = Color(0xFFE0402F);
  static const Color windowFocusHalo = Color(0x2418181B);
}

/// IcSemantic · MonochromeDark
abstract final class IcSemanticMonochromeDark {
  static const Color surfacePage = Color(0xFF09090B);
  static const Color surfaceSunk = Color(0xFF050507);
  static const Color surfaceCard = Color(0xFF18181B);
  static const Color surfaceElevated = Color(0xFF27272A);
  static const Color surfaceInk = Color(0xFF050507);
  static const Color surfaceChrome = Color(0xCC18181B);
  static const Color inkStrong = Color(0xFFFAFAFA);
  static const Color inkBody = Color(0xFFD4D4D8);
  static const Color inkMuted = Color(0xFFA1A1AA);
  static const Color inkSubtle = Color(0xFF71717A);
  static const Color inkOnInk = Color(0xFFFAFAFA);
  static const Color inkOnAccent = Color(0xFF09090B);
  static const Color borderHairline = Color(0xFF27272A);
  static const Color borderInput = Color(0xFF3F3F46);
  static const Color borderStrong = Color(0xFFFAFAFA);
  static const Color accentPrimary = Color(0xFFF4F4F5);
  static const Color accentHover = Color(0xFFE4E4E7);
  static const Color accentTint = Color(0x26F4F4F5);
  static const Color accentRing = Color(0x73F4F4F5);
  static const Color statusDone = Color(0xFF4ADE80);
  static const Color statusDoneBg = Color(0x244ADE80);
  static const Color statusWorking = Color(0xFFFBBF24);
  static const Color statusWorkingBg = Color(0x24FBBF24);
  static const Color statusError = Color(0xFFF87171);
  static const Color statusErrorBg = Color(0x24F87171);
  static const Color surfaceBubbleMine = Color(0xFFF4F4F5);
  static const Color inkOnBubbleMine = Color(0xFF09090B);
  static const Color scrim = Color(0x99000000);
  static const Color focusRingInner = Color(0xFF09090B);
  static const Color focusRingOuter = Color(0xFFF4F4F5);
  static const Color surfaceVellum = Color(0xD409090B);
  static const Color surfaceVellumSidebar = Color(0xCC18181B);
  static const Color surfaceVellumPill = Color(0xE618181B);
  static const Color borderSpecular = Color(0x14FFFFFF);
  static const Color borderSpecular2 = Color(0x1AFFFFFF);
  static const Color overlayHover = Color(0x14F5F2EB);
  static const Color overlaySelected = Color(0x1FF5F2EB);
  static const Color statusDestructiveBtn = Color(0xFFDC2626);
  static const Color windowFocusHalo = Color(0x24F4F4F5);
}

/// IcTypography · Default
abstract final class IcTypography {
  static const String fontEditorial = 'Newsreader';
  static const String fontDisplay = 'Plus Jakarta Sans';
  static const String fontUi = 'Inter';
  static const String fontMono = 'JetBrains Mono';
  static const double sizeCaption = 12;
  static const double lhCaption = 16;
  static const double sizeOverline = 11;
  static const double lhOverline = 14;
  static const double sizeBody = 14;
  static const double lhBody = 20;
  static const double sizeBodyLarge = 16;
  static const double lhBodyLarge = 24;
  static const double sizeSubtitle = 20;
  static const double lhSubtitle = 28;
  static const double sizeTitle = 28;
  static const double lhTitle = 36;
  static const double sizeTitleLarge = 36;
  static const double lhTitleLarge = 44;
  static const double sizeDisplay = 48;
  static const double lhDisplay = 56;
  static const double sizeEditorialBody = 16;
  static const double lhEditorialBody = 26;
  static const double sizeCodeBlock = 13;
  static const double lhCodeBlock = 20;
  static const double sizeCodeInline = 12;
  static const double lhCodeInline = 16;
  static const double sizeKeyCap = 11;
  static const double lhKeyCap = 14;
}

/// IcTypography · Compact
abstract final class IcTypographyCompact {
  static const String fontEditorial = 'Newsreader';
  static const String fontDisplay = 'Plus Jakarta Sans';
  static const String fontUi = 'Inter';
  static const String fontMono = 'JetBrains Mono';
  static const double sizeCaption = 11;
  static const double lhCaption = 15;
  static const double sizeOverline = 10;
  static const double lhOverline = 14;
  static const double sizeBody = 13;
  static const double lhBody = 18;
  static const double sizeBodyLarge = 15;
  static const double lhBodyLarge = 22;
  static const double sizeSubtitle = 18;
  static const double lhSubtitle = 26;
  static const double sizeTitle = 24;
  static const double lhTitle = 32;
  static const double sizeTitleLarge = 32;
  static const double lhTitleLarge = 40;
  static const double sizeDisplay = 42;
  static const double lhDisplay = 50;
  static const double sizeEditorialBody = 15;
  static const double lhEditorialBody = 24;
  static const double sizeCodeBlock = 12;
  static const double lhCodeBlock = 18;
  static const double sizeCodeInline = 11;
  static const double lhCodeInline = 15;
  static const double sizeKeyCap = 10;
  static const double lhKeyCap = 14;
}

/// IcTypography · Comfortable
abstract final class IcTypographyComfortable {
  static const String fontEditorial = 'Newsreader';
  static const String fontDisplay = 'Plus Jakarta Sans';
  static const String fontUi = 'Inter';
  static const String fontMono = 'JetBrains Mono';
  static const double sizeCaption = 13;
  static const double lhCaption = 18;
  static const double sizeOverline = 12;
  static const double lhOverline = 16;
  static const double sizeBody = 15;
  static const double lhBody = 22;
  static const double sizeBodyLarge = 18;
  static const double lhBodyLarge = 26;
  static const double sizeSubtitle = 22;
  static const double lhSubtitle = 30;
  static const double sizeTitle = 32;
  static const double lhTitle = 40;
  static const double sizeTitleLarge = 40;
  static const double lhTitleLarge = 48;
  static const double sizeDisplay = 54;
  static const double lhDisplay = 62;
  static const double sizeEditorialBody = 18;
  static const double lhEditorialBody = 28;
  static const double sizeCodeBlock = 14;
  static const double lhCodeBlock = 22;
  static const double sizeCodeInline = 13;
  static const double lhCodeInline = 18;
  static const double sizeKeyCap = 12;
  static const double lhKeyCap = 16;
}
