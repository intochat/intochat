import 'dart:ui' show Color;

/// Shared overlay, desktop, and presence chrome colours outside [UiColors].
abstract final class DesktopOverlayColors {
  static const Color launcherScrim = Color(0x66000000);
  static const Color paletteScrim = Color(0x55000000);
  static const Color presenceTooltipBg = Color(0xE6202632);
  static const Color pureWhite = Color(0xFFFFFFFF);
  static const Color pureBlack = Color(0xFF000000);
}

/// Colour pair for squircle app tiles and brand glyphs.
typedef TileGradient = ({Color top, Color bottom});

/// Canonical app tile gradient and glyph palette (`lib/src/design/app_icon/ic_app_icon.dart`).
abstract final class AppTilePalette {
  static const Color glyphWhite = Color(0xFFFFFFFF);
  static const Color tileBorder = Color(0x42FFFFFF);
  static const Color tileShadow = Color(0x38000000);
  static const Color shadeTarget = Color(0xFF000000);
  static const Color bitcoinTop = Color(0xFFF7931A);
  static const Color bitcoinBottom = Color(0xFFB45309);
  static const Color inoStarGold = Color(0xFFFFD166);
  static const Color aspireDeep = Color(0xFF7455DD);
  static const Color aspireMid = Color(0xFFB9AAEE);
  static const Color aspireLight = Color(0xFFDCD5F6);

  // ArtCraft family
  static const TileGradient photocraft = (
    top: Color(0xFF06B6D4),
    bottom: Color(0xFF0369A1),
  );
  static const TileGradient filmcraft = (
    top: Color(0xFFF43F5E),
    bottom: Color(0xFF9F1239),
  );
  static const TileGradient artcraft = (
    top: Color(0xFFC96442),
    bottom: Color(0xFF9A3412),
  );
  static const TileGradient vectorcraft = (
    top: Color(0xFFF59E0B),
    bottom: Color(0xFFB45309),
  );
  static const TileGradient lightcraft = (
    top: Color(0xFFEAB308),
    bottom: Color(0xFFA16207),
  );
  static const TileGradient effectcraft = (
    top: Color(0xFFD97706),
    bottom: Color(0xFF92400E),
  );
  static const TileGradient designcraft = (
    top: Color(0xFFEC4899),
    bottom: Color(0xFF9D174D),
  );
  static const TileGradient pdfcraft = (
    top: Color(0xFFEF4444),
    bottom: Color(0xFF991B1B),
  );
  static const TileGradient wordcraft = (
    top: Color(0xFF2563EB),
    bottom: Color(0xFF1E40AF),
  );
  static const TileGradient soundcraft = (
    top: Color(0xFF10B981),
    bottom: Color(0xFF065F46),
  );
  static const TileGradient deckcraft = (
    top: Color(0xFFF97316),
    bottom: Color(0xFF9A3412),
  );
  static const TileGradient cadcraft = (
    top: Color(0xFF0EA5E9),
    bottom: Color(0xFF075985),
  );
  static const TileGradient gridcraft = (
    top: Color(0xFF16A34A),
    bottom: Color(0xFF14532D),
  );
  static const TileGradient figcraft = (
    top: Color(0xFFD946EF),
    bottom: Color(0xFF86198F),
  );
  static const TileGradient texturecraft = (
    top: Color(0xFFD97706),
    bottom: Color(0xFF78350F),
  );
  static const TileGradient materialcraft = (
    top: Color(0xFFEA580C),
    bottom: Color(0xFF7C2D12),
  );
  static const TileGradient solidcraft = (
    top: Color(0xFF14B8A6),
    bottom: Color(0xFF115E59),
  );

  // Built-in OS apps
  static const TileGradient ino = (
    top: Color(0xFF3D7EFF),
    bottom: Color(0xFF1948C8),
  );
  static const TileGradient aspire = (
    top: Color(0xFF2D1674),
    bottom: Color(0xFF150A3A),
  );
  static const TileGradient muncly = (
    top: Color(0xFF272A32),
    bottom: Color(0xFF0C0D10),
  );
  static const TileGradient brain = (
    top: Color(0xFFC96442),
    bottom: Color(0xFF7C2D12),
  );
  static const TileGradient workspace = (
    top: Color(0xFF14B8A6),
    bottom: Color(0xFF0F766E),
  );
  static const TileGradient files = (
    top: Color(0xFF3B82F6),
    bottom: Color(0xFF1D4ED8),
  );
  static const TileGradient data = (
    top: Color(0xFF0EA5E9),
    bottom: Color(0xFF0369A1),
  );
  static const TileGradient markdraw = (
    top: Color(0xFFF6B73C),
    bottom: Color(0xFFC97B10),
  );
  static const TileGradient creator = (
    top: Color(0xFFFF5D8F),
    bottom: Color(0xFFB91C68),
  );
  static const TileGradient gallery = (
    top: Color(0xFF22C55E),
    bottom: Color(0xFF0D8A3E),
  );
  static const TileGradient tasks = (
    top: Color(0xFF3D7A5A),
    bottom: Color(0xFF22543D),
  );
  static const TileGradient trace = (
    top: Color(0xFF06B6D4),
    bottom: Color(0xFF0E7490),
  );
  static const TileGradient social = (
    top: Color(0xFFFB7185),
    bottom: Color(0xFFBE123C),
  );
  static const TileGradient settings = (
    top: Color(0xFF64748B),
    bottom: Color(0xFF334155),
  );
  static const TileGradient usage = (
    top: Color(0xFF38BDF8),
    bottom: Color(0xFF0284C7),
  );
  static const TileGradient emerald = (
    top: Color(0xFF10B981),
    bottom: Color(0xFF047857),
  );
  static const TileGradient indigo = (
    top: Color(0xFFC96442),
    bottom: Color(0xFF9A3412),
  );
}

/// Ino orb presence and surface palette (`lib/src/widgets/ino/ino_orb_v2.dart`).
abstract final class OrbPalette {
  static const Color idle = Color(0xFF34D399);
  static const Color listening = Color(0xFF38BDF8);
  static const Color working = Color(0xFFD97706);
  static const Color searching = Color(0xFFD97757);
  static const Color waiting = Color(0xFF60A5FA);
  static const Color paused = Color(0xFF94A3B8);
  static const Color attention = Color(0xFFF59E0B);
  static const Color disconnected = Color(0xFFEF4444);
  static const Color coreBackdrop = Color(0xFF090D16);
  static const Color labelPillBg = Color(0xCC0F172A);
}

/// Spatial desktop cluster colours (`lib/workspace/spatial_app_canvas.dart`).
abstract final class SpatialClusterColors {
  static const Color primary = Color(0xFF3D7EFF);
  static const Color studio = Color(0xFFFF5D8F);
  static const Color data = Color(0xFFF6B73C);
  static const Color system = Color(0xFFC96442);
}

/// 3D brain scene palette (`lib/src/design/brain_scene_3d.dart`).
abstract final class BrainScenePalette {
  static const Color goldTrail = Color(0xFFFFB800);
  static const Color highlight = Color(0xFFFFFFFF);
  static const Color shadow = Color(0xFF000000);
}

/// Flame 2D scene, prefab, and node palette (`lib/src/flame/*`).
abstract final class FlameScenePalette {
  static const Color stageBackground = Color(0xFF0B0F14);
  static const Color accent = Color(0xFF3D7EFF);
  static const Color grey = Color(0xFF9AA0A6);
  static const Color red = Color(0xFFE5484D);
  static const Color warm = Color(0xFFFF7A45);
  static const Color warning = Color(0xFFF59E0B);
  static const Color success = Color(0xFF10B981);
  static const Color successBright = Color(0xFF34D399);
  static const Color info = Color(0xFF38BDF8);
  static const Color errorSoft = Color(0xFFF87171);
  static const Color pausedSlate = Color(0xFF8A93A3);
  static const Color mutedSlate = Color(0xFF9AA4B2);
  static const Color white = Color(0xFFFFFFFF);
  static const Color white80 = Color(0xCCFFFFFF);
  static const Color white55 = Color(0x8CFFFFFF);
  static const Color white95 = Color(0xF2FFFFFF);
  static const Color white22 = Color(0x38FFFFFF);
  static const Color black = Color(0xFF000000);
  static const Color textPrimary = Color(0xFFE6EDF3);
  static const Color textLight = Color(0xFFF1F5F9);
  static const Color textBright = Color(0xFFF8FAFC);
  static const Color textIce = Color(0xFFEFF6FF);
  static const Color textSky = Color(0xFFE0F2FE);
  static const Color textRose = Color(0xFFFFE4E6);
  static const Color badgeSageBg = Color(0xFFE4EEE5);
  static const Color badgeSageBorder = Color(0xFF397B63);
  static const Color badgeSageText = Color(0xFF263934);
  static const Color leafShadow = Color(0x243C6D50);
  static const Color leafMutedTop = Color(0xFFE2E8E1);
  static const Color leafMutedBottom = Color(0xFFC5CEC4);
  static const Color leafTop = Color(0xFFE9F4DF);
  static const Color leafBottom = Color(0xFFC2D9B7);
  static const Color leafBorder = Color(0xFFD0E0C7);
  static const Color leafStem = Color(0xFF405E48);
  static const Color nodeAccentDefault = Color(0xFF7FB069);
  static const Color nodeFrameBg = Color(0xFF060A10);
  static const Color nodeRimBase = Color(0xFF0E1622);
  static const Color nodeTopBase = Color(0xFF1C2736);
  static const Color nodeBottomBase = Color(0xFF0F1620);
  static const Color nodeInnerBg = Color(0xFF0A1018);
  static const Color nodeTooltipBg = Color(0xEE0B121C);
  static const Color errorOverlayBg = Color(0xEE2B0E14);

  /// Constructs an opaque colour from a 24-bit RGB integer parsed from scene JSON.
  static Color opaqueRgb(int rgb) => Color(0xFF000000 | rgb);
}
