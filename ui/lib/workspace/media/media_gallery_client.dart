import 'dart:async';
import 'dart:typed_data';

import '../../src/composition/brain_session_controller.dart';
import '../files/files_browser_client.dart';
import 'media_gallery_models.dart';

/// Injectable transport contract for the native Consumer Media & Creations Gallery (`app.media`).
abstract interface class MediaGalleryClient {
  Future<List<MediaAssetItem>> listAssets();

  Future<Uint8List?> fetchPreviewBytes(MediaAssetItem item);

  Stream<Map<String, dynamic>> watchChanges();
}

/// Live [MediaGalleryClient] backed by [FilesBrowserClient] across connected Brain storages.
final class BrainMediaGalleryClient implements MediaGalleryClient {
  BrainMediaGalleryClient({
    FilesBrowserClient? filesClient,
    BrainSessionController? session,
  }) : assert(
         filesClient != null || session != null,
         'Provide filesClient or session.',
       ),
       _files = filesClient ?? BrainFilesBrowserClient(session: session!);

  final FilesBrowserClient _files;

  @override
  Future<List<MediaAssetItem>> listAssets() async {
    final storages = await _files.listStorages();
    final collected = <MediaAssetItem>[];
    final seenPaths = <String>{};

    for (final storage in storages) {
      if (storage.error != null && storage.error!.isNotEmpty) continue;
      await _collectFolderAssets(
        connection: storage.connection,
        storageLabel: storage.label.isEmpty ? 'Workspace' : storage.label,
        folderId: null,
        depth: 0,
        maxDepth: 2,
        collected: collected,
        seenPaths: seenPaths,
      );
    }

    collected.sort((a, b) {
      final am = a.modifiedAt?.millisecondsSinceEpoch ?? 0;
      final bm = b.modifiedAt?.millisecondsSinceEpoch ?? 0;
      final byDate = bm.compareTo(am);
      return byDate != 0
          ? byDate
          : a.name.toLowerCase().compareTo(b.name.toLowerCase());
    });
    return List.unmodifiable(collected);
  }

  Future<void> _collectFolderAssets({
    required String connection,
    required String storageLabel,
    required String? folderId,
    required int depth,
    required int maxDepth,
    required List<MediaAssetItem> collected,
    required Set<String> seenPaths,
  }) async {
    final page = await _files.browse(
      connection: connection,
      folderId: folderId,
      pageSize: 120,
    );
    final subfolders = <FileItemDto>[];
    for (final item in page.items) {
      if (item.isFolder) {
        if (depth < maxDepth && !item.name.startsWith('.')) {
          subfolders.add(item);
        }
        continue;
      }
      final asset = MediaAssetItem.tryFromFileItem(
        item,
        storageLabel: storageLabel,
      );
      if (asset != null && seenPaths.add(asset.id)) {
        collected.add(asset);
      }
    }

    for (final folder in subfolders.take(8)) {
      await _collectFolderAssets(
        connection: connection,
        storageLabel: storageLabel,
        folderId: folder.id,
        depth: depth + 1,
        maxDepth: maxDepth,
        collected: collected,
        seenPaths: seenPaths,
      );
    }
  }

  @override
  Future<Uint8List?> fetchPreviewBytes(MediaAssetItem item) async {
    if (!item.isRasterImage) return null;
    final url = item.contentUrl;
    if (url != null && url.isNotEmpty) {
      return _files.downloadBytes(url);
    }
    return null;
  }

  @override
  Stream<Map<String, dynamic>> watchChanges() => _files.watchChanges();
}
