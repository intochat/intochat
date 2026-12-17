// Variables exported from FigCraft.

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
  static const double radiusButton = 10;
  static const double radiusInput = 12;
  static const double radiusCard = 14;
  static const double radiusWindow = 16;
  static const double radiusBubble = 18;
  static const double radiusPanel = 20;
  static const double radiusPill = 999;
  static const double typeMicro = 11;
  static const double typeGroup = 11.5;
  static const double typeLabelSm = 12;
  static const double typeCaption = 12.5;
  static const double typeCompact = 13;
  static const double typeInput = 13.5;
  static const double typeBody = 14;
  static const double typeCardTitle = 15;
  static const double typeApprovalTitle = 16;
  static const double typePopoverTitle = 17;
  static const double typeSheetTitle = 20;
  static const double typeHeroTitle = 28;
  static const double typePageTitle = 30;
  static const double typeDisplayNum = 40;
  static const double motionFast = 120;
  static const double motionBase = 200;
  static const double motionSlow = 340;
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
  static const double typeDocumentBody = 14.5;
  static const double motionMorph = 220;
  static const double motionReduced = 0;
}

/// IcSemantic · WarmPaperLight
abstract final class IcSemantic {
  static const Color surfacePage = Color(0xFFFBFAF7);
  static const Color surfaceSunk = Color(0xFFF2EFE9);
  static const Color surfaceCard = Color(0xFFFFFFFF);
  static const Color surfaceElevated = Color(0xFFF5F3EE);
  static const Color surfaceInk = Color(0xFF17140F);
  static const Color surfaceChrome = Color(0xE6FFFFFF);
  static const Color surfaceTitleBarFocused = Color(0xFFF2EFE9);
  static const Color surfaceTitleBarBlurred = Color(0xFFFBFAF7);
  static const Color inkStrong = Color(0xFF17140F);
  static const Color inkBody = Color(0xFF2A251E);
  static const Color inkMuted = Color(0xFF7C7264);
  static const Color inkSubtle = Color(0xFF9C9182);
  static const Color inkOnInk = Color(0xFFFBFAF7);
  static const Color inkOnAccent = Color(0xFFFFFFFF);
  static const Color borderHairline = Color(0xFFE4DFD5);
  static const Color borderInput = Color(0xFFC2B9AB);
  static const Color borderStrong = Color(0xFF17140F);
  static const Color borderSpecular = Color(0xFFE4DFD5);
  static const Color borderChrome = Color(0xFFE4DFD5);
  static const Color accentPrimary = Color(0xFF1F5EFF);
  static const Color accentHover = Color(0xFF1541C7);
  static const Color accentCopy = Color(0xFF1F5EFF);
  static const Color statusDone = Color(0xFF12A150);
  static const Color statusDoneBg = Color(0xFFE1F6EA);
  static const Color statusWorking = Color(0xFFE8A317);
  static const Color statusWorkingBg = Color(0xFFFCF1DA);
  static const Color statusError = Color(0xFFE0402F);
  static const Color statusErrorBg = Color(0xFFFCE7E3);
  static const Color statusIdle = Color(0xFF9C9182);
  static const Color chartContext = Color(0xFF9C9182);
  static const Color accentTint = Color(0xFFE7EEFF);
  static const Color accentRing = Color(0x591F5EFF);
  static const Color overlayHover = Color(0x0A17140F);
  static const Color overlaySelected = Color(0x1217140F);
  static const Color accentOnInk = Color(0xFF8FB0FF);
  static const Color windowFocusHalo = Color(0x241F5EFF);
  static const Color statusNeedsYou = Color(0xFF1F5EFF);
  static const Color statusNeedsYouBg = Color(0xFFE7EEFF);
  static const Color surfaceBubbleMine = Color(0xFF17140F);
  static const Color inkOnBubbleMine = Color(0xFFFBFAF7);
  static const Color overlayBarHover = Color(0x0F17140F);
}

/// IcSemantic · WarmPaperDark
abstract final class IcSemanticWarmPaperDark {
  static const Color surfacePage = Color(0xFF17140F);
  static const Color surfaceSunk = Color(0xFF110F0B);
  static const Color surfaceCard = Color(0xFF2A251E);
  static const Color surfaceElevated = Color(0xFF332D25);
  static const Color surfaceInk = Color(0xFF110F0B);
  static const Color surfaceChrome = Color(0xE62A251E);
  static const Color surfaceTitleBarFocused = Color(0xFF332D25);
  static const Color surfaceTitleBarBlurred = Color(0xFF2A251E);
  static const Color inkStrong = Color(0xFFFBFAF7);
  static const Color inkBody = Color(0xFFF0ECE4);
  static const Color inkMuted = Color(0xFF9C9182);
  static const Color inkSubtle = Color(0xFF7C7264);
  static const Color inkOnInk = Color(0xFFFBFAF7);
  static const Color inkOnAccent = Color(0xFFFFFFFF);
  static const Color borderHairline = Color(0xFF423B31);
  static const Color borderInput = Color(0xFF5E554A);
  static const Color borderStrong = Color(0xFFF0ECE4);
  static const Color borderSpecular = Color(0x14FFFFFF);
  static const Color borderChrome = Color(0xFF423B31);
  static const Color accentPrimary = Color(0xFF4B7DFF);
  static const Color accentHover = Color(0xFF1F5EFF);
  static const Color accentCopy = Color(0xFFFBFAF7);
  static const Color statusDone = Color(0xFF8FE0AF);
  static const Color statusDoneBg = Color(0x2912A150);
  static const Color statusWorking = Color(0xFFF6D28A);
  static const Color statusWorkingBg = Color(0x29E8A317);
  static const Color statusError = Color(0xFFF3A99F);
  static const Color statusErrorBg = Color(0x29E0402F);
  static const Color statusIdle = Color(0xFF7C7264);
  static const Color chartContext = Color(0xFF9C9182);
  static const Color accentTint = Color(0x294B7DFF);
  static const Color accentRing = Color(0x734B7DFF);
  static const Color overlayHover = Color(0x14FBFAF7);
  static const Color overlaySelected = Color(0x1FFBFAF7);
  static const Color accentOnInk = Color(0xFF82A6FF);
  static const Color windowFocusHalo = Color(0x244B7DFF);
  static const Color statusNeedsYou = Color(0xFF4B7DFF);
  static const Color statusNeedsYouBg = Color(0x294B7DFF);
  static const Color surfaceBubbleMine = Color(0xFFFBFAF7);
  static const Color inkOnBubbleMine = Color(0xFF17140F);
  static const Color overlayBarHover = Color(0x1AFBFAF7);
}

/// IcSemantic · FluentAcrylicLight
abstract final class IcSemanticFluentAcrylicLight {
  static const Color surfacePage = Color(0xFFF7F6F2);
  static const Color surfaceSunk = Color(0xDAEDEAE2);
  static const Color surfaceCard = Color(0xE8FFFFFF);
  static const Color surfaceElevated = Color(0xCCFFFFFF);
  static const Color surfaceInk = Color(0xFF14161D);
  static const Color surfaceChrome = Color(0xCCFFFFFF);
  static const Color surfaceTitleBarFocused = Color(0xD9F1EFE9);
  static const Color surfaceTitleBarBlurred = Color(0xCCF8F7F4);
  static const Color inkStrong = Color(0xFF12141A);
  static const Color inkBody = Color(0xFF252830);
  static const Color inkMuted = Color(0xFF686D7A);
  static const Color inkSubtle = Color(0xFF8E94A2);
  static const Color inkOnInk = Color(0xFFFFFFFF);
  static const Color inkOnAccent = Color(0xFFFFFFFF);
  static const Color borderHairline = Color(0xFFDDE0E7);
  static const Color borderInput = Color(0xFFB8BECB);
  static const Color borderStrong = Color(0xFF12141A);
  static const Color borderSpecular = Color(0x99FFFFFF);
  static const Color borderChrome = Color(0xB3FFFFFF);
  static const Color accentPrimary = Color(0xFF2563EB);
  static const Color accentHover = Color(0xFF1D4ED8);
  static const Color accentCopy = Color(0xFF2563EB);
  static const Color statusDone = Color(0xFF10B981);
  static const Color statusDoneBg = Color(0xFFDFF9EE);
  static const Color statusWorking = Color(0xFFF59E0B);
  static const Color statusWorkingBg = Color(0xFFFEF3C7);
  static const Color statusError = Color(0xFFEF4444);
  static const Color statusErrorBg = Color(0xFFFEE2E2);
  static const Color statusIdle = Color(0xFF8E94A2);
  static const Color chartContext = Color(0xFF8E94A2);
  static const Color accentTint = Color(0xFFE0EAFF);
  static const Color accentRing = Color(0x592563EB);
  static const Color overlayHover = Color(0x0A12141A);
  static const Color overlaySelected = Color(0x1212141A);
  static const Color accentOnInk = Color(0xFF8FB0FF);
  static const Color windowFocusHalo = Color(0x242563EB);
  static const Color statusNeedsYou = Color(0xFF2563EB);
  static const Color statusNeedsYouBg = Color(0xFFE0EAFF);
  static const Color surfaceBubbleMine = Color(0xFF17140F);
  static const Color inkOnBubbleMine = Color(0xFFFBFAF7);
  static const Color overlayBarHover = Color(0x0F17140F);
}

/// IcSemantic · FluentAcrylicDark
abstract final class IcSemanticFluentAcrylicDark {
  static const Color surfacePage = Color(0xFF11131A);
  static const Color surfaceSunk = Color(0xCC0B0D13);
  static const Color surfaceCard = Color(0xD91B1F2B);
  static const Color surfaceElevated = Color(0xFF171B26);
  static const Color surfaceInk = Color(0xFF090B10);
  static const Color surfaceChrome = Color(0xBF171B26);
  static const Color surfaceTitleBarFocused = Color(0xD9222736);
  static const Color surfaceTitleBarBlurred = Color(0xBF181C26);
  static const Color inkStrong = Color(0xFFF8FAFC);
  static const Color inkBody = Color(0xFFE2E8F0);
  static const Color inkMuted = Color(0xFF94A3B8);
  static const Color inkSubtle = Color(0xFF64748B);
  static const Color inkOnInk = Color(0xFFF8FAFC);
  static const Color inkOnAccent = Color(0xFFFFFFFF);
  static const Color borderHairline = Color(0xFF2A3040);
  static const Color borderInput = Color(0xFF3E475E);
  static const Color borderStrong = Color(0xFFF1F5F9);
  static const Color borderSpecular = Color(0x2EFFFFFF);
  static const Color borderChrome = Color(0x38FFFFFF);
  static const Color accentPrimary = Color(0xFF3B82F6);
  static const Color accentHover = Color(0xFF2563EB);
  static const Color accentCopy = Color(0xFF60A5FA);
  static const Color statusDone = Color(0xFF34D399);
  static const Color statusDoneBg = Color(0x2910B981);
  static const Color statusWorking = Color(0xFFFBBF24);
  static const Color statusWorkingBg = Color(0x29F59E0B);
  static const Color statusError = Color(0xFFF87171);
  static const Color statusErrorBg = Color(0x29EF4444);
  static const Color statusIdle = Color(0xFF64748B);
  static const Color chartContext = Color(0xFF94A3B8);
  static const Color accentTint = Color(0x333B82F6);
  static const Color accentRing = Color(0x733B82F6);
  static const Color overlayHover = Color(0x14F8FAFC);
  static const Color overlaySelected = Color(0x1FF8FAFC);
  static const Color accentOnInk = Color(0xFF82A6FF);
  static const Color windowFocusHalo = Color(0x243B82F6);
  static const Color statusNeedsYou = Color(0xFF3B82F6);
  static const Color statusNeedsYouBg = Color(0x333B82F6);
  static const Color surfaceBubbleMine = Color(0xFFFBFAF7);
  static const Color inkOnBubbleMine = Color(0xFF17140F);
  static const Color overlayBarHover = Color(0x1AFBFAF7);
}

/// IcSemantic · SpatialGlassDark
abstract final class IcSemanticSpatialGlassDark {
  static const Color surfacePage = Color(0xB80B101B);
  static const Color surfaceSunk = Color(0xB3070A12);
  static const Color surfaceCard = Color(0xC7161F30);
  static const Color surfaceElevated = Color(0xA6131C2E);
  static const Color surfaceInk = Color(0xFF060911);
  static const Color surfaceChrome = Color(0xA6131C2E);
  static const Color surfaceTitleBarFocused = Color(0xCC1E293B);
  static const Color surfaceTitleBarBlurred = Color(0xA6131C2E);
  static const Color inkStrong = Color(0xFFF8FAFC);
  static const Color inkBody = Color(0xFFE2E8F0);
  static const Color inkMuted = Color(0xFF94A3B8);
  static const Color inkSubtle = Color(0xFF64748B);
  static const Color inkOnInk = Color(0xFFF8FAFC);
  static const Color inkOnAccent = Color(0xFF082F49);
  static const Color borderHairline = Color(0x4094A3B8);
  static const Color borderInput = Color(0x6694A3B8);
  static const Color borderStrong = Color(0xFFF8FAFC);
  static const Color borderSpecular = Color(0x45FFFFFF);
  static const Color borderChrome = Color(0x4DFFFFFF);
  static const Color accentPrimary = Color(0xFF38BDF8);
  static const Color accentHover = Color(0xFF0284C7);
  static const Color accentCopy = Color(0xFF38BDF8);
  static const Color statusDone = Color(0xFF34D399);
  static const Color statusDoneBg = Color(0x2910B981);
  static const Color statusWorking = Color(0xFFFBBF24);
  static const Color statusWorkingBg = Color(0x29F59E0B);
  static const Color statusError = Color(0xFFFB7185);
  static const Color statusErrorBg = Color(0x29E11D48);
  static const Color statusIdle = Color(0xFF64748B);
  static const Color chartContext = Color(0xFF94A3B8);
  static const Color accentTint = Color(0x3338BDF8);
  static const Color accentRing = Color(0x7338BDF8);
  static const Color overlayHover = Color(0x14F8FAFC);
  static const Color overlaySelected = Color(0x1FF8FAFC);
  static const Color accentOnInk = Color(0xFF82A6FF);
  static const Color windowFocusHalo = Color(0x2438BDF8);
  static const Color statusNeedsYou = Color(0xFF38BDF8);
  static const Color statusNeedsYouBg = Color(0x3338BDF8);
  static const Color surfaceBubbleMine = Color(0xFFFBFAF7);
  static const Color inkOnBubbleMine = Color(0xFF17140F);
  static const Color overlayBarHover = Color(0x1AFBFAF7);
}

/// IcSemantic · LinearCarbonDark
abstract final class IcSemanticLinearCarbonDark {
  static const Color surfacePage = Color(0xFF0D0E12);
  static const Color surfaceSunk = Color(0xFF090A0D);
  static const Color surfaceCard = Color(0xFF15171E);
  static const Color surfaceElevated = Color(0xFF1C1F29);
  static const Color surfaceInk = Color(0xFF07080A);
  static const Color surfaceChrome = Color(0xD914161D);
  static const Color surfaceTitleBarFocused = Color(0xFF1B1E27);
  static const Color surfaceTitleBarBlurred = Color(0xFF13151B);
  static const Color inkStrong = Color(0xFFF4F5F8);
  static const Color inkBody = Color(0xFFD8DAE0);
  static const Color inkMuted = Color(0xFF8A8F9E);
  static const Color inkSubtle = Color(0xFF5C606E);
  static const Color inkOnInk = Color(0xFFF4F5F8);
  static const Color inkOnAccent = Color(0xFFFFFFFF);
  static const Color borderHairline = Color(0xFF232630);
  static const Color borderInput = Color(0xFF343846);
  static const Color borderStrong = Color(0xFFF4F5F8);
  static const Color borderSpecular = Color(0x24FFFFFF);
  static const Color borderChrome = Color(0xFF262934);
  static const Color accentPrimary = Color(0xFFD97757);
  static const Color accentHover = Color(0xFFC96442);
  static const Color accentCopy = Color(0xFFE69175);
  static const Color statusDone = Color(0xFF4CB782);
  static const Color statusDoneBg = Color(0x294CB782);
  static const Color statusWorking = Color(0xFFF2C94C);
  static const Color statusWorkingBg = Color(0x29F2C94C);
  static const Color statusError = Color(0xFFEB5757);
  static const Color statusErrorBg = Color(0x29EB5757);
  static const Color statusIdle = Color(0xFF5C606E);
  static const Color chartContext = Color(0xFF8A8F9E);
  static const Color accentTint = Color(0x33D97757);
  static const Color accentRing = Color(0x73D97757);
  static const Color overlayHover = Color(0x14F4F5F8);
  static const Color overlaySelected = Color(0x1FF4F5F8);
  static const Color accentOnInk = Color(0xFF82A6FF);
  static const Color windowFocusHalo = Color(0x24D97757);
  static const Color statusNeedsYou = Color(0xFFD97757);
  static const Color statusNeedsYouBg = Color(0x33D97757);
  static const Color surfaceBubbleMine = Color(0xFFFBFAF7);
  static const Color inkOnBubbleMine = Color(0xFF17140F);
  static const Color overlayBarHover = Color(0x1AFBFAF7);
}

/// IcSemantic · CyberSynapticDark
abstract final class IcSemanticCyberSynapticDark {
  static const Color surfacePage = Color(0xFF060B0E);
  static const Color surfaceSunk = Color(0xD9040709);
  static const Color surfaceCard = Color(0xD90C151B);
  static const Color surfaceElevated = Color(0xBF091217);
  static const Color surfaceInk = Color(0xFF030608);
  static const Color surfaceChrome = Color(0xBF091217);
  static const Color surfaceTitleBarFocused = Color(0xD90F1E26);
  static const Color surfaceTitleBarBlurred = Color(0xBF091217);
  static const Color inkStrong = Color(0xFFECFDF5);
  static const Color inkBody = Color(0xFFD1FAE5);
  static const Color inkMuted = Color(0xFF6EE7B7);
  static const Color inkSubtle = Color(0xFF34D399);
  static const Color inkOnInk = Color(0xFFECFDF5);
  static const Color inkOnAccent = Color(0xFF022C22);
  static const Color borderHairline = Color(0xFF132A2E);
  static const Color borderInput = Color(0xFF1E464B);
  static const Color borderStrong = Color(0xFF34D399);
  static const Color borderSpecular = Color(0x4010B981);
  static const Color borderChrome = Color(0x4D10B981);
  static const Color accentPrimary = Color(0xFF10B981);
  static const Color accentHover = Color(0xFF059669);
  static const Color accentCopy = Color(0xFF34D399);
  static const Color statusDone = Color(0xFF34D399);
  static const Color statusDoneBg = Color(0x2910B981);
  static const Color statusWorking = Color(0xFFFBBF24);
  static const Color statusWorkingBg = Color(0x29F59E0B);
  static const Color statusError = Color(0xFFF87171);
  static const Color statusErrorBg = Color(0x29EF4444);
  static const Color statusIdle = Color(0xFF34D399);
  static const Color chartContext = Color(0xFF06B6D4);
  static const Color accentTint = Color(0x2910B981);
  static const Color accentRing = Color(0x7310B981);
  static const Color overlayHover = Color(0x14ECFDF5);
  static const Color overlaySelected = Color(0x1FECFDF5);
  static const Color accentOnInk = Color(0xFF82A6FF);
  static const Color windowFocusHalo = Color(0x2410B981);
  static const Color statusNeedsYou = Color(0xFF10B981);
  static const Color statusNeedsYouBg = Color(0x2910B981);
  static const Color surfaceBubbleMine = Color(0xFFFBFAF7);
  static const Color inkOnBubbleMine = Color(0xFF17140F);
  static const Color overlayBarHover = Color(0x1AFBFAF7);
}

/// IcSemantic · NordicTacticalDark
abstract final class IcSemanticNordicTacticalDark {
  static const Color surfacePage = Color(0xFF0F1419);
  static const Color surfaceSunk = Color(0xFF0A0E12);
  static const Color surfaceCard = Color(0xFF172029);
  static const Color surfaceElevated = Color(0xFF212C38);
  static const Color surfaceInk = Color(0xFF0A0E12);
  static const Color surfaceChrome = Color(0xCC172029);
  static const Color surfaceTitleBarFocused = Color(0xFF212C38);
  static const Color surfaceTitleBarBlurred = Color(0xFF172029);
  static const Color inkStrong = Color(0xFFE6EDF3);
  static const Color inkBody = Color(0xFFC9D1D9);
  static const Color inkMuted = Color(0xFF8B949E);
  static const Color inkSubtle = Color(0xFF6E7681);
  static const Color inkOnInk = Color(0xFFE6EDF3);
  static const Color inkOnAccent = Color(0xFF0F1419);
  static const Color borderHairline = Color(0xFF263240);
  static const Color borderInput = Color(0xFF303E50);
  static const Color borderStrong = Color(0xFF38485C);
  static const Color borderSpecular = Color(0x2438BDF8);
  static const Color borderChrome = Color(0xFF263240);
  static const Color accentPrimary = Color(0xFF38BDF8);
  static const Color accentHover = Color(0xFF7DD3FC);
  static const Color accentCopy = Color(0xFF7DD3FC);
  static const Color statusDone = Color(0xFF3FB950);
  static const Color statusDoneBg = Color(0x223FB950);
  static const Color statusWorking = Color(0xFFD29922);
  static const Color statusWorkingBg = Color(0x24D29922);
  static const Color statusError = Color(0xFFF85149);
  static const Color statusErrorBg = Color(0x24F85149);
  static const Color statusIdle = Color(0xFF6E7681);
  static const Color chartContext = Color(0xFF8B949E);
  static const Color accentTint = Color(0x2938BDF8);
  static const Color accentRing = Color(0x7338BDF8);
  static const Color overlayHover = Color(0x14E6EDF3);
  static const Color overlaySelected = Color(0x1FE6EDF3);
  static const Color accentOnInk = Color(0xFF82A6FF);
  static const Color windowFocusHalo = Color(0x2438BDF8);
  static const Color statusNeedsYou = Color(0xFF38BDF8);
  static const Color statusNeedsYouBg = Color(0x2938BDF8);
  static const Color surfaceBubbleMine = Color(0xFFFBFAF7);
  static const Color inkOnBubbleMine = Color(0xFF17140F);
  static const Color overlayBarHover = Color(0x1AFBFAF7);
}

/// IcSemantic · SpatialGlassLight
abstract final class IcSemanticSpatialGlassLight {
  static const Color surfacePage = Color(0xCCF1F5F9);
  static const Color surfaceSunk = Color(0xB3E2E8F0);
  static const Color surfaceCard = Color(0xD9FFFFFF);
  static const Color surfaceElevated = Color(0xB8FFFFFF);
  static const Color surfaceInk = Color(0xFF0F172A);
  static const Color surfaceChrome = Color(0xB8FFFFFF);
  static const Color surfaceTitleBarFocused = Color(0xCCE2E8F0);
  static const Color surfaceTitleBarBlurred = Color(0xB3F1F5F9);
  static const Color inkStrong = Color(0xFF0F172A);
  static const Color inkBody = Color(0xFF1E293B);
  static const Color inkMuted = Color(0xFF64748B);
  static const Color inkSubtle = Color(0xFF94A3B8);
  static const Color inkOnInk = Color(0xFFFFFFFF);
  static const Color inkOnAccent = Color(0xFFFFFFFF);
  static const Color borderHairline = Color(0x99CBD5E1);
  static const Color borderInput = Color(0xFF94A3B8);
  static const Color borderStrong = Color(0xFF0F172A);
  static const Color borderSpecular = Color(0xCCFFFFFF);
  static const Color borderChrome = Color(0xCCFFFFFF);
  static const Color accentPrimary = Color(0xFF0284C7);
  static const Color accentHover = Color(0xFF0369A1);
  static const Color accentCopy = Color(0xFF0284C7);
  static const Color statusDone = Color(0xFF059669);
  static const Color statusDoneBg = Color(0xFFD1FAE5);
  static const Color statusWorking = Color(0xFFD97706);
  static const Color statusWorkingBg = Color(0xFFFEF3C7);
  static const Color statusError = Color(0xFFE11D48);
  static const Color statusErrorBg = Color(0xFFFFE4E6);
  static const Color statusIdle = Color(0xFF94A3B8);
  static const Color chartContext = Color(0xFF64748B);
  static const Color accentTint = Color(0xFFE0F2FE);
  static const Color accentRing = Color(0x590284C7);
  static const Color overlayHover = Color(0x0A0F172A);
  static const Color overlaySelected = Color(0x120F172A);
  static const Color accentOnInk = Color(0xFF8FB0FF);
  static const Color windowFocusHalo = Color(0x240284C7);
  static const Color statusNeedsYou = Color(0xFF0284C7);
  static const Color statusNeedsYouBg = Color(0xFFE0F2FE);
  static const Color surfaceBubbleMine = Color(0xFF17140F);
  static const Color inkOnBubbleMine = Color(0xFFFBFAF7);
  static const Color overlayBarHover = Color(0x0F17140F);
}

/// IcSemantic · FluentWarmMicaLight
abstract final class IcSemanticFluentWarmMicaLight {
  static const Color surfacePage = Color(0xFFF7F4EF);
  static const Color surfaceSunk = Color(0xFFEDE8DF);
  static const Color surfaceCard = Color(0xFFFFFFFF);
  static const Color surfaceElevated = Color(0xFFFFFFFF);
  static const Color surfaceInk = Color(0xFF1C1917);
  static const Color surfaceChrome = Color(0xD9FFFFFF);
  static const Color surfaceTitleBarFocused = Color(0xFFEDE8DF);
  static const Color surfaceTitleBarBlurred = Color(0xFFF7F4EF);
  static const Color inkStrong = Color(0xFF1C1917);
  static const Color inkBody = Color(0xFF292524);
  static const Color inkMuted = Color(0xFF57534E);
  static const Color inkSubtle = Color(0xFF78716C);
  static const Color inkOnInk = Color(0xFFFFFFFF);
  static const Color inkOnAccent = Color(0xFFFFFFFF);
  static const Color borderHairline = Color(0xFFE5DFD5);
  static const Color borderInput = Color(0xFFDDD6CA);
  static const Color borderStrong = Color(0xFFD6CEC2);
  static const Color borderSpecular = Color(0xB3FFFFFF);
  static const Color borderChrome = Color(0xFFE5DFD5);
  static const Color accentPrimary = Color(0xFFD97706);
  static const Color accentHover = Color(0xFFB45309);
  static const Color accentCopy = Color(0xFFB45309);
  static const Color statusDone = Color(0xFF059669);
  static const Color statusDoneBg = Color(0x18059669);
  static const Color statusWorking = Color(0xFFD97706);
  static const Color statusWorkingBg = Color(0x18D97706);
  static const Color statusError = Color(0xFFDC2626);
  static const Color statusErrorBg = Color(0x18DC2626);
  static const Color statusIdle = Color(0xFF78716C);
  static const Color chartContext = Color(0xFF57534E);
  static const Color accentTint = Color(0x1FD97706);
  static const Color accentRing = Color(0x59D97706);
  static const Color overlayHover = Color(0x0A1C1917);
  static const Color overlaySelected = Color(0x121C1917);
  static const Color accentOnInk = Color(0xFF8FB0FF);
  static const Color windowFocusHalo = Color(0x24D97706);
  static const Color statusNeedsYou = Color(0xFFD97706);
  static const Color statusNeedsYouBg = Color(0x1FD97706);
  static const Color surfaceBubbleMine = Color(0xFF17140F);
  static const Color inkOnBubbleMine = Color(0xFFFBFAF7);
  static const Color overlayBarHover = Color(0x0F17140F);
}

/// IcSemantic · FluentWarmMicaDark
abstract final class IcSemanticFluentWarmMicaDark {
  static const Color surfacePage = Color(0xFF141210);
  static const Color surfaceSunk = Color(0xFF0E0C0A);
  static const Color surfaceCard = Color(0xFF1F1C18);
  static const Color surfaceElevated = Color(0xFF29241F);
  static const Color surfaceInk = Color(0xFF0E0C0A);
  static const Color surfaceChrome = Color(0xCC1F1C18);
  static const Color surfaceTitleBarFocused = Color(0xFF29241F);
  static const Color surfaceTitleBarBlurred = Color(0xFF1F1C18);
  static const Color inkStrong = Color(0xFFFAF7F2);
  static const Color inkBody = Color(0xFFE6E0D6);
  static const Color inkMuted = Color(0xFFA69D90);
  static const Color inkSubtle = Color(0xFF787065);
  static const Color inkOnInk = Color(0xFFFAF7F2);
  static const Color inkOnAccent = Color(0xFF141210);
  static const Color borderHairline = Color(0xFF2E2924);
  static const Color borderInput = Color(0xFF38322C);
  static const Color borderStrong = Color(0xFF423B34);
  static const Color borderSpecular = Color(0x22FFFFFF);
  static const Color borderChrome = Color(0xFF2E2924);
  static const Color accentPrimary = Color(0xFFF59E0B);
  static const Color accentHover = Color(0xFFFBBF24);
  static const Color accentCopy = Color(0xFFFBBF24);
  static const Color statusDone = Color(0xFF34D399);
  static const Color statusDoneBg = Color(0x2234D399);
  static const Color statusWorking = Color(0xFFFBBF24);
  static const Color statusWorkingBg = Color(0x24FBBF24);
  static const Color statusError = Color(0xFFF87171);
  static const Color statusErrorBg = Color(0x24F87171);
  static const Color statusIdle = Color(0xFF787065);
  static const Color chartContext = Color(0xFFA69D90);
  static const Color accentTint = Color(0x26F59E0B);
  static const Color accentRing = Color(0x66F59E0B);
  static const Color overlayHover = Color(0x14FAF7F2);
  static const Color overlaySelected = Color(0x1FFAF7F2);
  static const Color accentOnInk = Color(0xFF82A6FF);
  static const Color windowFocusHalo = Color(0x24F59E0B);
  static const Color statusNeedsYou = Color(0xFFF59E0B);
  static const Color statusNeedsYouBg = Color(0x26F59E0B);
  static const Color surfaceBubbleMine = Color(0xFFFBFAF7);
  static const Color inkOnBubbleMine = Color(0xFF17140F);
  static const Color overlayBarHover = Color(0x1AFBFAF7);
}

/// IcSemantic · NordicTacticalLight
abstract final class IcSemanticNordicTacticalLight {
  static const Color surfacePage = Color(0xFFF0F4F8);
  static const Color surfaceSunk = Color(0xFFE2E8F0);
  static const Color surfaceCard = Color(0xFFFFFFFF);
  static const Color surfaceElevated = Color(0xFFFFFFFF);
  static const Color surfaceInk = Color(0xFF0F172A);
  static const Color surfaceChrome = Color(0xD9FFFFFF);
  static const Color surfaceTitleBarFocused = Color(0xFFE2E8F0);
  static const Color surfaceTitleBarBlurred = Color(0xFFF0F4F8);
  static const Color inkStrong = Color(0xFF0F172A);
  static const Color inkBody = Color(0xFF1E293B);
  static const Color inkMuted = Color(0xFF475569);
  static const Color inkSubtle = Color(0xFF64748B);
  static const Color inkOnInk = Color(0xFFFFFFFF);
  static const Color inkOnAccent = Color(0xFFFFFFFF);
  static const Color borderHairline = Color(0xFFCBD5E1);
  static const Color borderInput = Color(0xFFCBD5E1);
  static const Color borderStrong = Color(0xFF94A3B8);
  static const Color borderSpecular = Color(0xB3FFFFFF);
  static const Color borderChrome = Color(0xFFCBD5E1);
  static const Color accentPrimary = Color(0xFF0284C7);
  static const Color accentHover = Color(0xFF0369A1);
  static const Color accentCopy = Color(0xFF0284C7);
  static const Color statusDone = Color(0xFF16A34A);
  static const Color statusDoneBg = Color(0x1816A34A);
  static const Color statusWorking = Color(0xFFD97706);
  static const Color statusWorkingBg = Color(0x18D97706);
  static const Color statusError = Color(0xFFDC2626);
  static const Color statusErrorBg = Color(0x18DC2626);
  static const Color statusIdle = Color(0xFF64748B);
  static const Color chartContext = Color(0xFF475569);
  static const Color accentTint = Color(0x1F0284C7);
  static const Color accentRing = Color(0x590284C7);
  static const Color overlayHover = Color(0x0A0F172A);
  static const Color overlaySelected = Color(0x120F172A);
  static const Color accentOnInk = Color(0xFF8FB0FF);
  static const Color windowFocusHalo = Color(0x240284C7);
  static const Color statusNeedsYou = Color(0xFF0284C7);
  static const Color statusNeedsYouBg = Color(0x1F0284C7);
  static const Color surfaceBubbleMine = Color(0xFF17140F);
  static const Color inkOnBubbleMine = Color(0xFFFBFAF7);
  static const Color overlayBarHover = Color(0x0F17140F);
}

/// IcDensity · Compact
abstract final class IcDensity {
  static const double controlHeightSm = 26;
  static const double controlHeightMd = 32;
  static const double controlHeightLg = 36;
  static const double controlIconBtn = 24;
  static const double controlIconBtnSm = 20;
  static const double rowHeight = 28;
  static const double rowTableHeight = 38;
  static const double controlPadXSm = 8;
  static const double controlPadXMd = 12;
  static const double cardPad = 14;
  static const double sheetPad = 20;
}

/// IcDensity · Comfortable
abstract final class IcDensityComfortable {
  static const double controlHeightSm = 30;
  static const double controlHeightMd = 36;
  static const double controlHeightLg = 40;
  static const double controlIconBtn = 28;
  static const double controlIconBtnSm = 24;
  static const double rowHeight = 32;
  static const double rowTableHeight = 44;
  static const double controlPadXSm = 10;
  static const double controlPadXMd = 14;
  static const double cardPad = 18;
  static const double sheetPad = 24;
}

/// IcDensity · Spacious
abstract final class IcDensitySpacious {
  static const double controlHeightSm = 34;
  static const double controlHeightMd = 40;
  static const double controlHeightLg = 44;
  static const double controlIconBtn = 44;
  static const double controlIconBtnSm = 28;
  static const double rowHeight = 36;
  static const double rowTableHeight = 50;
  static const double controlPadXSm = 12;
  static const double controlPadXMd = 18;
  static const double cardPad = 22;
  static const double sheetPad = 28;
}

/// IntoChat Surfaces & Ink · Light
abstract final class IntoChatSurfacesInk {
  static const Color surfaceSunk = Color(0xFFF2EFE9);
  static const Color surfacePage = Color(0xFFFBFAF7);
  static const Color surfaceCard = Color(0xFFFFFFFF);
  static const Color surfaceElevated = Color(0xFFFFFFFF);
  static const Color inkStrong = Color(0xFF17140F);
  static const Color inkBody = Color(0xFF2E2921);
  static const Color inkMuted = Color(0xFF6E6558);
  static const Color accentPrimary = Color(0xFF1F5EFF);
  static const Color accentCopy = Color(0xFF194ED8);
  static const Color borderHairline = Color(0xFFE6E0D5);
  static const Color borderControl = Color(0xFFCFC7B8);
  static const Color borderSpecular = Color(0xFFFFFFFF);
}

/// IntoChat Surfaces & Ink · Dark
abstract final class IntoChatSurfacesInkDark {
  static const Color surfaceSunk = Color(0xFF110F0B);
  static const Color surfacePage = Color(0xFF17140F);
  static const Color surfaceCard = Color(0xFF2A251E);
  static const Color surfaceElevated = Color(0xFF2B261E);
  static const Color inkStrong = Color(0xFFFBFAF7);
  static const Color inkBody = Color(0xFFEDE8DF);
  static const Color inkMuted = Color(0xFFA59A8B);
  static const Color accentPrimary = Color(0xFF4B7DFF);
  static const Color accentCopy = Color(0xFF82A6FF);
  static const Color borderHairline = Color(0xFF363027);
  static const Color borderControl = Color(0xFF4F473B);
  static const Color borderSpecular = Color(0xFF3D362C);
}
