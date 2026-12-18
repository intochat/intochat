import 'dart:async';

import 'package:flutter/foundation.dart';

import 'media_gallery_client.dart';
import 'media_gallery_models.dart';

/// Reactive controller managing category filtering (`All`, `Photos & Raster`,
/// `Vectors & UI`, `Video & Audio`, `3D & CAD`, `AI & Space Media`), search
/// query filtering, selection, and full-bleed lightbox inspection.
final class MediaGalleryController extends ChangeNotifier {
  MediaGalleryController({required this.client});

  final MediaGalleryClient client;

  StreamSubscription<Map<String, dynamic>>? _changeSub;
  final Map<String, Uint8List> _previewCache = <String, Uint8List>{};
  bool _disposed = false;

  bool _loading = false;
  String? _error;
  List<MediaAssetItem> _allItems = const [];
  MediaGalleryCategory _activeCategory = MediaGalleryCategory.all;
  String _searchQuery = '';
  String? _selectedId;
  String? _lightboxItemId;
  bool _lightboxLoading = false;

  bool get loading => _loading;
  String? get error => _error;
  List<MediaAssetItem> get allItems => _allItems;
  MediaGalleryCategory get activeCategory => _activeCategory;
  String get searchQuery => _searchQuery;
  String? get selectedId => _selectedId;
  bool get lightboxLoading => _lightboxLoading;
  bool get isLightboxOpen => lightboxItem != null;

  List<MediaAssetItem> get filteredItems {
    final q = _searchQuery.trim().toLowerCase();
    return [
      for (final item in _allItems)
        if (_matchesCategory(item) && _matchesQuery(item, q))
          _previewCache.containsKey(item.id)
              ? item.copyWith(previewBytes: _previewCache[item.id])
              : item,
    ];
  }

  MediaAssetItem? get selectedItem {
    final id = _selectedId;
    if (id == null) return null;
    for (final item in filteredItems) {
      if (item.id == id) return item;
    }
    return null;
  }

  MediaAssetItem? get lightboxItem {
    final id = _lightboxItemId;
    if (id == null) return null;
    for (final item in _allItems) {
      if (item.id == id) {
        return _previewCache.containsKey(item.id)
            ? item.copyWith(previewBytes: _previewCache[item.id])
            : item;
      }
    }
    return null;
  }

  int countForCategory(MediaGalleryCategory category) {
    if (category == MediaGalleryCategory.all) return _allItems.length;
    var count = 0;
    for (final item in _allItems) {
      if (item.category == category) count++;
    }
    return count;
  }

  Future<void> initialize() async {
    unawaited(_changeSub?.cancel());
    _changeSub = client.watchChanges().listen((_) {
      unawaited(refresh());
    }, onError: (Object _) {});
    await refresh();
  }

  Future<void> refresh() async {
    _loading = true;
    _error = null;
    _notify();
    try {
      final loaded = await client.listAssets();
      if (_disposed) return;
      _allItems = loaded;
      for (final item in loaded) {
        if (item.previewBytes != null) {
          _previewCache[item.id] = item.previewBytes!;
        }
      }
      _loading = false;
      _notify();
    } catch (err) {
      if (_disposed) return;
      _loading = false;
      _error = '$err';
      _notify();
    }
  }

  void setCategory(MediaGalleryCategory category) {
    if (_activeCategory == category) return;
    _activeCategory = category;
    _notify();
  }

  void setSearchQuery(String query) {
    if (_searchQuery == query) return;
    _searchQuery = query;
    _notify();
  }

  void selectItem(String? itemId) {
    if (_selectedId == itemId) return;
    _selectedId = itemId;
    _notify();
  }

  Future<void> openLightbox(MediaAssetItem item) async {
    _selectedId = item.id;
    _lightboxItemId = item.id;
    if (item.previewBytes != null) {
      _previewCache[item.id] = item.previewBytes!;
      _notify();
      return;
    }
    if (_previewCache.containsKey(item.id) || !item.isRasterImage) {
      _notify();
      return;
    }

    _lightboxLoading = true;
    _notify();
    try {
      final bytes = await client.fetchPreviewBytes(item);
      if (_disposed) return;
      if (bytes != null) {
        _previewCache[item.id] = bytes;
      }
    } catch (_) {
      // Fall back to clean icon preview inside lightbox.
    } finally {
      if (!_disposed) {
        _lightboxLoading = false;
        _notify();
      }
    }
  }

  void closeLightbox() {
    if (_lightboxItemId == null) return;
    _lightboxItemId = null;
    _lightboxLoading = false;
    _notify();
  }

  void stepLightbox(int delta) {
    final currentId = _lightboxItemId;
    if (currentId == null) return;
    final list = filteredItems;
    if (list.isEmpty) return;
    final idx = list.indexWhere((i) => i.id == currentId);
    if (idx < 0) return;
    final nextIdx = (idx + delta).clamp(0, list.length - 1);
    if (nextIdx != idx) {
      unawaited(openLightbox(list[nextIdx]));
    }
  }

  bool _matchesCategory(MediaAssetItem item) =>
      _activeCategory == MediaGalleryCategory.all ||
      item.category == _activeCategory;

  bool _matchesQuery(MediaAssetItem item, String query) {
    if (query.isEmpty) return true;
    return item.name.toLowerCase().contains(query) ||
        item.path.toLowerCase().contains(query) ||
        item.extension.toLowerCase().contains(query) ||
        item.targetStudioTitle.toLowerCase().contains(query) ||
        item.provenance.toLowerCase().contains(query);
  }

  void _notify() {
    if (!_disposed) notifyListeners();
  }

  @override
  void dispose() {
    _disposed = true;
    unawaited(_changeSub?.cancel());
    super.dispose();
  }
}
