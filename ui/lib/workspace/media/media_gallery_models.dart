import 'package:flutter/foundation.dart';

import '../files/artcraft_file_routing.dart';
import '../files/files_browser_client.dart';

/// Canonical consumer Media & Creations Gallery filter categories.
enum MediaGalleryCategory {
  all('All'),
  photosRaster('Photos & Raster'),
  vectorsUi('Vectors & UI'),
  videoAudio('Video & Audio'),
  threeDCad('3D & CAD'),
  aiSpaceMedia('AI & Space Media');

  const MediaGalleryCategory(this.label);

  final String label;

  static MediaGalleryCategory fromLabel(String? raw) {
    if (raw == null || raw.trim().isEmpty) return MediaGalleryCategory.all;
    final clean = raw.trim().toLowerCase();
    for (final cat in MediaGalleryCategory.values) {
      if (cat.label.toLowerCase() == clean || cat.name.toLowerCase() == clean) {
        return cat;
      }
    }
    return MediaGalleryCategory.all;
  }
}

/// Immutable creative asset item displayed in the native Flutter Gallery (`app.media`).
@immutable
final class MediaAssetItem {
  const MediaAssetItem({
    required this.id,
    required this.name,
    required this.path,
    required this.connection,
    required this.category,
    required this.targetStudioId,
    required this.targetStudioTitle,
    required this.provenance,
    this.sizeBytes,
    this.modifiedAt,
    this.contentUrl,
    this.dimensionsLabel,
    this.previewBytes,
  });

  final String id;
  final String name;
  final String path;
  final String connection;
  final MediaGalleryCategory category;
  final String targetStudioId;
  final String targetStudioTitle;
  final String provenance;
  final int? sizeBytes;
  final DateTime? modifiedAt;
  final String? contentUrl;
  final String? dimensionsLabel;
  final Uint8List? previewBytes;

  String get extension {
    final dot = name.lastIndexOf('.');
    return dot < 0 || dot == name.length - 1
        ? ''
        : name.substring(dot + 1).toLowerCase();
  }

  String get formatBadge =>
      extension.isEmpty ? 'ASSET' : extension.toUpperCase();

  bool get isRasterImage =>
      const {'png', 'jpg', 'jpeg', 'webp', 'gif', 'avif'}.contains(extension);

  String get editButtonLabel => 'Edit in $targetStudioTitle';

  String get openStudioUri =>
      ArtCraftFileRouting.buildOpenStudioUri(targetStudioId, path);

  MediaAssetItem copyWith({Uint8List? previewBytes}) => MediaAssetItem(
    id: id,
    name: name,
    path: path,
    connection: connection,
    category: category,
    targetStudioId: targetStudioId,
    targetStudioTitle: targetStudioTitle,
    provenance: provenance,
    sizeBytes: sizeBytes,
    modifiedAt: modifiedAt,
    contentUrl: contentUrl,
    dimensionsLabel: dimensionsLabel,
    previewBytes: previewBytes ?? this.previewBytes,
  );

  /// Classifies a workspace [FileItemDto] into a [MediaAssetItem] if it is a
  /// visual, audio, video, UI design, 3D/CAD, or AI/Space creation asset.
  static MediaAssetItem? tryFromFileItem(
    FileItemDto file, {
    String storageLabel = 'Workspace',
  }) {
    if (file.isFolder) return null;
    final ext = file.extension;
    if (ext.isEmpty) return null;

    final docPath = ArtCraftFileRouting.documentPathOf(file);
    final lowerPath = docPath.toLowerCase();
    final isAiOrSpace =
        lowerPath.contains('/spaces/') ||
        lowerPath.contains('/ai/') ||
        lowerPath.contains('.ai-gen.') ||
        lowerPath.contains('generated') ||
        file.flags.contains('ai') ||
        file.flags.contains('space');

    final classification = _classifyExtension(ext, isAiOrSpace: isAiOrSpace);
    if (classification == null) return null;

    final provenance = isAiOrSpace
        ? 'AI & Space Media · $storageLabel'
        : '$storageLabel Creation';

    return MediaAssetItem(
      id: '${file.connection}:${file.id}',
      name: file.name,
      path: docPath,
      connection: file.connection,
      category: classification.$1,
      targetStudioId: classification.$2,
      targetStudioTitle: classification.$3,
      provenance: provenance,
      sizeBytes: file.sizeBytes,
      modifiedAt: file.modifiedAt,
      contentUrl: file.contentUrl,
    );
  }

  static (MediaGalleryCategory, String, String)? _classifyExtension(
    String ext, {
    required bool isAiOrSpace,
  }) {
    return switch (ext) {
      'png' ||
      'jpg' ||
      'jpeg' ||
      'webp' ||
      'psd' ||
      'avif' ||
      'gif' ||
      'tiff' => (
        isAiOrSpace
            ? MediaGalleryCategory.aiSpaceMedia
            : MediaGalleryCategory.photosRaster,
        'photocraft',
        'PhotoCraft',
      ),
      'dng' ||
      'cr2' ||
      'cr3' ||
      'nef' ||
      'arw' ||
      'raf' => (MediaGalleryCategory.photosRaster, 'lightcraft', 'LightCraft'),
      'svg' || 'ai' || 'eps' || 'vcproj' => (
        MediaGalleryCategory.vectorsUi,
        'vectorcraft',
        'VectorCraft',
      ),
      'fig' ||
      'figcraft' => (MediaGalleryCategory.vectorsUi, 'figcraft', 'FigCraft'),
      'mp4' || 'mov' || 'fcproj' || 'mkv' || 'webm' => (
        isAiOrSpace
            ? MediaGalleryCategory.aiSpaceMedia
            : MediaGalleryCategory.videoAudio,
        'filmcraft',
        'FilmCraft',
      ),
      'wav' ||
      'flac' ||
      'mp3' ||
      'ogg' ||
      'm4a' ||
      'scproj' => (MediaGalleryCategory.videoAudio, 'soundcraft', 'SoundCraft'),
      'glb' ||
      'gltf' ||
      'blend' ||
      'obj' ||
      'fbx' ||
      'usdz' => (MediaGalleryCategory.threeDCad, 'solidcraft', 'SolidCraft'),
      'step' ||
      'stp' ||
      'iges' ||
      'igs' ||
      'dxf' ||
      'dwg' ||
      'stl' => (MediaGalleryCategory.threeDCad, 'cadcraft', 'CADCraft'),
      'tcproj' ||
      'hdr' ||
      'exr' => (MediaGalleryCategory.threeDCad, 'texturecraft', 'TextureCraft'),
      'mcproj' || 'sbsar' => (
        MediaGalleryCategory.threeDCad,
        'materialcraft',
        'MaterialCraft',
      ),
      _ => null,
    };
  }
}
