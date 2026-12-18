import 'package:flutter/foundation.dart';

import 'files_browser_client.dart';

/// Target ArtCraft studio resolution for a workspace file extension.
@immutable
final class ArtCraftStudioRoute {
  const ArtCraftStudioRoute({
    required this.studioId,
    required this.studioTitle,
    required this.opensDirectlyOnActivate,
  });

  final String studioId;
  final String studioTitle;

  /// When `true`, double-clicking or pressing Enter on the file in Files opens
  /// its dedicated ArtCraft studio window directly; when `false` (e.g. `.png`),
  /// double-clicking opens Quick View while exposing `Edit in PhotoCraft`.
  final bool opensDirectlyOnActivate;
}

/// Canonical extension-to-ArtCraft standalone studio window routing table.
abstract final class ArtCraftFileRouting {
  static const Map<String, (String, String, bool)> _byExt = {
    // VectorCraft
    'svg': ('vectorcraft', 'VectorCraft', true),
    'ai': ('vectorcraft', 'VectorCraft', true),
    'eps': ('vectorcraft', 'VectorCraft', true),
    'vcproj': ('vectorcraft', 'VectorCraft', true),
    // FigCraft
    'fig': ('figcraft', 'FigCraft', true),
    'figcraft': ('figcraft', 'FigCraft', true),
    // FilmCraft
    'fcproj': ('filmcraft', 'FilmCraft', true),
    'mp4': ('filmcraft', 'FilmCraft', true),
    'mov': ('filmcraft', 'FilmCraft', true),
    'mkv': ('filmcraft', 'FilmCraft', true),
    'webm': ('filmcraft', 'FilmCraft', true),
    // GridCraft
    'xlsx': ('gridcraft', 'GridCraft', true),
    'xls': ('gridcraft', 'GridCraft', true),
    'ods': ('gridcraft', 'GridCraft', true),
    'tsv': ('gridcraft', 'GridCraft', true),
    // PhotoCraft (edit action for raster images; direct launch for .psd)
    'psd': ('photocraft', 'PhotoCraft', true),
    'png': ('photocraft', 'PhotoCraft', false),
    'jpg': ('photocraft', 'PhotoCraft', false),
    'jpeg': ('photocraft', 'PhotoCraft', false),
    'webp': ('photocraft', 'PhotoCraft', false),
    'avif': ('photocraft', 'PhotoCraft', false),
    'gif': ('photocraft', 'PhotoCraft', false),
    'tiff': ('photocraft', 'PhotoCraft', false),
    // SolidCraft (3D scenes & Blender files)
    'glb': ('solidcraft', 'SolidCraft', true),
    'gltf': ('solidcraft', 'SolidCraft', true),
    'blend': ('solidcraft', 'SolidCraft', true),
    'obj': ('solidcraft', 'SolidCraft', true),
    'fbx': ('solidcraft', 'SolidCraft', true),
    'usdz': ('solidcraft', 'SolidCraft', true),
    // CADCraft
    'step': ('cadcraft', 'CADCraft', true),
    'stp': ('cadcraft', 'CADCraft', true),
    'iges': ('cadcraft', 'CADCraft', true),
    'igs': ('cadcraft', 'CADCraft', true),
    'dxf': ('cadcraft', 'CADCraft', true),
    'dwg': ('cadcraft', 'CADCraft', true),
    'stl': ('cadcraft', 'CADCraft', true),
    // LightCraft
    'dng': ('lightcraft', 'LightCraft', true),
    'cr2': ('lightcraft', 'LightCraft', true),
    'cr3': ('lightcraft', 'LightCraft', true),
    'nef': ('lightcraft', 'LightCraft', true),
    'arw': ('lightcraft', 'LightCraft', true),
    'raf': ('lightcraft', 'LightCraft', true),
    // EffectCraft / DesignCraft / PdfCraft / WordCraft / SoundCraft / DeckCraft / Texture / Material
    'ecproj': ('effectcraft', 'EffectCraft', true),
    'dcproj': ('designcraft', 'DesignCraft', true),
    'idml': ('designcraft', 'DesignCraft', true),
    'pdf': ('pdfcraft', 'PdfCraft', true),
    'docx': ('wordcraft', 'WordCraft', true),
    'doc': ('wordcraft', 'WordCraft', true),
    'odt': ('wordcraft', 'WordCraft', true),
    'rtf': ('wordcraft', 'WordCraft', true),
    'scproj': ('soundcraft', 'SoundCraft', true),
    'wav': ('soundcraft', 'SoundCraft', true),
    'flac': ('soundcraft', 'SoundCraft', true),
    'mp3': ('soundcraft', 'SoundCraft', true),
    'ogg': ('soundcraft', 'SoundCraft', true),
    'm4a': ('soundcraft', 'SoundCraft', true),
    'pptx': ('deckcraft', 'DeckCraft', true),
    'ppt': ('deckcraft', 'DeckCraft', true),
    'odp': ('deckcraft', 'DeckCraft', true),
    'key': ('deckcraft', 'DeckCraft', true),
    'tcproj': ('texturecraft', 'TextureCraft', true),
    'hdr': ('texturecraft', 'TextureCraft', true),
    'exr': ('texturecraft', 'TextureCraft', true),
    'mcproj': ('materialcraft', 'MaterialCraft', true),
    'sbsar': ('materialcraft', 'MaterialCraft', true),
  };

  /// Resolves the standalone ArtCraft studio route for [fileNameOrPath], or
  /// `null` if no ArtCraft studio handles its extension.
  static ArtCraftStudioRoute? resolve(String? fileNameOrPath) {
    if (fileNameOrPath == null || fileNameOrPath.trim().isEmpty) return null;
    final clean = fileNameOrPath.trim();
    final dot = clean.lastIndexOf('.');
    if (dot < 0 || dot == clean.length - 1) return null;
    final ext = clean.substring(dot + 1).toLowerCase();
    final match = _byExt[ext];
    if (match == null) return null;
    return ArtCraftStudioRoute(
      studioId: match.$1,
      studioTitle: match.$2,
      opensDirectlyOnActivate: match.$3,
    );
  }

  /// Resolves the canonical VFS document path for [item].
  static String documentPathOf(FileItemDto item) {
    final display = item.displayPath?.trim();
    if (display != null && display.isNotEmpty) {
      return display.startsWith('/') ? display : '/$display';
    }
    final id = item.id.trim();
    if (id.startsWith('/')) return id;
    final mount = _mountPrefixForConnection(item.connection);
    return '$mount/${item.name}';
  }

  static String _mountPrefixForConnection(String connection) {
    final lower = connection.trim().toLowerCase();
    if (lower.contains('/local-disk/') || lower.contains('/windows/')) {
      return '/local';
    }
    if (lower.contains('/google-drive/')) {
      return '/drive';
    }
    return '/work';
  }

  /// Builds the `os://window/open?app=<studioId>&input=<encodedPath>` URI that
  /// opens the standalone ArtCraft studio window on [documentPath].
  static String buildOpenStudioUri(String studioId, String documentPath) =>
      'os://window/open?app=$studioId&input=${Uri.encodeQueryComponent(documentPath)}';
}
