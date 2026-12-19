import 'dart:async';

import 'package:flutter/foundation.dart';

import 'files_browser_client.dart';

enum FilesViewMode { list, grid }

enum FilesSortField { name, type, size, modified }

final class FilesLocation {
  const FilesLocation({required this.connection, this.folderId});

  final String connection;
  final String? folderId;

  @override
  bool operator ==(Object other) =>
      other is FilesLocation &&
      other.connection == connection &&
      other.folderId == folderId;

  @override
  int get hashCode => Object.hash(connection, folderId);
}

final class FilesClipboardEntry {
  const FilesClipboardEntry({
    required this.connection,
    required this.item,
    required this.isMove,
  });

  final String connection;
  final FileItemDto item;
  final bool isMove;
}

/// Controller for the native Flutter Files workspace (`DESIGN.md §15.2`).
class FilesWorkspaceController extends ChangeNotifier {
  FilesWorkspaceController({required this.client});

  final FilesBrowserClient client;
  StreamSubscription<Map<String, dynamic>>? _changeSub;
  bool _disposed = false;
  int _browseEpoch = 0;
  int _previewEpoch = 0;

  List<StorageSummaryDto> _storages = const [];
  String? _activeConnection;
  String? _activeFolderId;
  List<BreadcrumbDto> _breadcrumbs = const [];
  List<FileItemDto> _items = const [];
  String? _nextCursor;
  String? _uploadTicketBaseUrl;
  bool _loading = false;
  String? _error;
  String? _statusMessage;

  FilesViewMode _viewMode = FilesViewMode.list;
  FilesSortField _sortField = FilesSortField.name;
  bool _sortAscending = true;

  final List<FilesLocation> _backStack = [];
  final List<FilesLocation> _forwardStack = [];

  final Set<String> _expandedFolders = {};
  final Map<String, List<FileItemDto>> _treeChildren = {};

  final Set<String> _selectedIds = {};
  String? _anchorId;
  String? _cursorId;

  FilesClipboardEntry? _clipboard;

  String _searchQuery = '';
  bool _searchEverywhere = false;
  bool _searching = false;
  SearchResultsDto? _searchResults;

  bool _quickViewOpen = false;
  bool _previewLoading = false;
  FilePreviewDto? _preview;
  Uint8List? _previewBytes;

  List<OperationStatusDto> _operations = const [];

  // ── Getters ────────────────────────────────────────────────────────────────

  List<StorageSummaryDto> get storages => _storages;
  String? get activeConnection => _activeConnection;
  String? get activeFolderId => _activeFolderId;
  List<BreadcrumbDto> get breadcrumbs => _breadcrumbs;
  String? get nextCursor => _nextCursor;
  String? get uploadTicketBaseUrl => _uploadTicketBaseUrl;
  bool get loading => _loading;
  String? get error => _error;
  String? get statusMessage => _statusMessage;

  FilesViewMode get viewMode => _viewMode;
  FilesSortField get sortField => _sortField;
  bool get sortAscending => _sortAscending;

  bool get canGoBack => _backStack.isNotEmpty;
  bool get canGoForward => _forwardStack.isNotEmpty;
  bool get canGoUp => _activeFolderId != null && _breadcrumbs.isNotEmpty;
  bool get canCreateInCurrentFolder =>
      _activeConnection != null &&
      _activeFolderId != null &&
      _activeFolderId!.trim().isNotEmpty;

  Set<String> get expandedFolders => Set.unmodifiable(_expandedFolders);
  List<FileItemDto> childrenOf(String folderKey) =>
      _treeChildren[folderKey] ?? const [];

  Set<String> get selectedIds => Set.unmodifiable(_selectedIds);
  String? get anchorId => _anchorId;
  String? get cursorId => _cursorId;
  FilesClipboardEntry? get clipboard => _clipboard;

  String get searchQuery => _searchQuery;
  bool get searchEverywhere => _searchEverywhere;
  bool get searching => _searching;
  bool get isSearchActive => _searchQuery.trim().isNotEmpty;
  SearchResultsDto? get searchResults => _searchResults;

  bool get quickViewOpen => _quickViewOpen;
  bool get previewLoading => _previewLoading;
  FilePreviewDto? get preview => _preview;
  Uint8List? get previewBytes => _previewBytes;

  List<OperationStatusDto> get operations => _operations;
  List<OperationStatusDto> get activeOperations =>
      _operations.where((o) => o.isActive).toList(growable: false);

  StorageSummaryDto? get activeStorage {
    final conn = _activeConnection;
    if (conn == null) return null;
    for (final s in _storages) {
      if (s.connection == conn) return s;
    }
    return null;
  }

  /// Sorted directory items (folders first, then sorted by [_sortField]).
  List<FileItemDto> get sortedItems {
    final copy = List<FileItemDto>.of(_items);
    copy.sort((a, b) {
      if (a.isFolder != b.isFolder) return a.isFolder ? -1 : 1;
      int cmp;
      switch (_sortField) {
        case FilesSortField.name:
          cmp = a.name.toLowerCase().compareTo(b.name.toLowerCase());
        case FilesSortField.type:
          cmp = a.typeLabel.toLowerCase().compareTo(b.typeLabel.toLowerCase());
        case FilesSortField.size:
          cmp = (a.sizeBytes ?? -1).compareTo(b.sizeBytes ?? -1);
        case FilesSortField.modified:
          final am = a.modifiedAt?.millisecondsSinceEpoch ?? 0;
          final bm = b.modifiedAt?.millisecondsSinceEpoch ?? 0;
          cmp = am.compareTo(bm);
      }
      if (cmp == 0) {
        cmp = a.name.toLowerCase().compareTo(b.name.toLowerCase());
      }
      return _sortAscending ? cmp : -cmp;
    });
    return copy;
  }

  List<FileItemDto> get selectedItems {
    final all = isSearchActive
        ? [
            for (final g in _searchResults?.groups ?? const <SearchGroupDto>[])
              ...g.items,
          ]
        : sortedItems;
    return [
      for (final item in all)
        if (_selectedIds.contains(item.id)) item,
    ];
  }

  FileItemDto? get primarySelectedItem {
    final items = selectedItems;
    return items.isEmpty ? null : items.first;
  }

  // ── Lifecycle ──────────────────────────────────────────────────────────────

  Future<void> initialize() async {
    unawaited(_changeSub?.cancel());
    _changeSub = client.watchChanges().listen((_) {
      unawaited(refresh());
    }, onError: (Object _) {});
    await loadStorages();
  }

  @override
  void dispose() {
    _disposed = true;
    unawaited(_changeSub?.cancel());
    super.dispose();
  }

  void _notify() {
    if (!_disposed) notifyListeners();
  }

  // ── Loading & Navigation ───────────────────────────────────────────────────

  Future<void> loadStorages() async {
    _loading = true;
    _error = null;
    _notify();
    try {
      _storages = await client.listStorages();
      _operations = await client.listOperations();
      if (_activeConnection == null && _storages.isNotEmpty) {
        await browse(_storages.first.connection, pushHistory: false);
      } else {
        _loading = false;
        _notify();
      }
    } catch (e) {
      _loading = false;
      _error = '$e';
      _notify();
    }
  }

  Future<void> browse(
    String connection, {
    String? folderId,
    bool pushHistory = true,
  }) async {
    final next = FilesLocation(connection: connection, folderId: folderId);
    if (pushHistory && _activeConnection != null) {
      final current = FilesLocation(
        connection: _activeConnection!,
        folderId: _activeFolderId,
      );
      if (current != next) {
        _backStack.add(current);
        _forwardStack.clear();
      }
    }

    final epoch = ++_browseEpoch;
    _activeConnection = connection;
    _activeFolderId = folderId;
    _searchQuery = '';
    _searchResults = null;
    _searching = false;
    _loading = true;
    _error = null;
    _selectedIds.clear();
    _anchorId = null;
    _cursorId = null;
    _notify();

    try {
      final page = await client.browse(
        connection: connection,
        folderId: folderId,
      );
      if (_disposed || epoch != _browseEpoch) return;
      _breadcrumbs = page.breadcrumbs;
      _items = page.items;
      _nextCursor = page.nextCursor;
      _uploadTicketBaseUrl = page.uploadTicketBaseUrl;
      _error = page.error;
      _loading = false;
      _notify();
    } catch (e) {
      if (_disposed || epoch != _browseEpoch) return;
      _loading = false;
      _error = '$e';
      _notify();
    }
  }

  Future<void> loadMore() async {
    final conn = _activeConnection;
    final cursor = _nextCursor;
    if (conn == null || cursor == null || _loading) return;
    try {
      final page = await client.browse(
        connection: conn,
        folderId: _activeFolderId,
        cursor: cursor,
      );
      if (_disposed) return;
      final seen = {for (final item in _items) item.id};
      _items = [
        ..._items,
        for (final item in page.items)
          if (seen.add(item.id)) item,
      ];
      _nextCursor = page.nextCursor;
      _notify();
    } catch (e) {
      _statusMessage = 'Could not load more items: $e';
      _notify();
    }
  }

  Future<void> refresh() async {
    final conn = _activeConnection;
    try {
      _operations = await client.listOperations();
    } catch (_) {}
    if (conn == null) {
      await loadStorages();
      return;
    }
    if (isSearchActive) {
      await runSearch(_searchQuery, everywhere: _searchEverywhere);
      return;
    }
    await browse(conn, folderId: _activeFolderId, pushHistory: false);
  }

  Future<void> goBack() async {
    if (_backStack.isEmpty) return;
    if (_activeConnection != null) {
      _forwardStack.add(
        FilesLocation(
          connection: _activeConnection!,
          folderId: _activeFolderId,
        ),
      );
    }
    final target = _backStack.removeLast();
    await browse(
      target.connection,
      folderId: target.folderId,
      pushHistory: false,
    );
  }

  Future<void> goForward() async {
    if (_forwardStack.isEmpty) return;
    if (_activeConnection != null) {
      _backStack.add(
        FilesLocation(
          connection: _activeConnection!,
          folderId: _activeFolderId,
        ),
      );
    }
    final target = _forwardStack.removeLast();
    await browse(
      target.connection,
      folderId: target.folderId,
      pushHistory: false,
    );
  }

  Future<void> goUp() async {
    final conn = _activeConnection;
    if (conn == null || !canGoUp) return;
    final parentId = _breadcrumbs.length >= 2
        ? _breadcrumbs[_breadcrumbs.length - 2].id
        : null;
    await browse(conn, folderId: parentId);
  }

  // ── Sidebar Folder Tree ────────────────────────────────────────────────────

  String treeKey(String connection, String folderId) =>
      '$connection::$folderId';

  Future<void> toggleTreeFolder(String connection, String folderId) async {
    final key = treeKey(connection, folderId);
    if (_expandedFolders.contains(key)) {
      _expandedFolders.remove(key);
      _notify();
      return;
    }
    _expandedFolders.add(key);
    _notify();
    if (!_treeChildren.containsKey(key)) {
      try {
        final page = await client.browse(
          connection: connection,
          folderId: folderId,
        );
        if (_disposed) return;
        _treeChildren[key] = page.items
            .where((i) => i.isFolder)
            .toList(growable: false);
        _notify();
      } catch (_) {}
    }
  }

  // ── View & Sort ────────────────────────────────────────────────────────────

  void setViewMode(FilesViewMode mode) {
    if (_viewMode == mode) return;
    _viewMode = mode;
    _notify();
  }

  void setSort(FilesSortField field) {
    if (_sortField == field) {
      _sortAscending = !_sortAscending;
    } else {
      _sortField = field;
      _sortAscending = true;
    }
    _notify();
  }

  // ── Selection ──────────────────────────────────────────────────────────────

  void selectSingle(String itemId) {
    _selectedIds
      ..clear()
      ..add(itemId);
    _anchorId = itemId;
    _cursorId = itemId;
    _notify();
    if (_quickViewOpen) {
      final item = primarySelectedItem;
      if (item != null && !item.isFolder) {
        unawaited(_loadPreview(item));
      }
    }
  }

  void toggleSelect(String itemId) {
    if (_selectedIds.contains(itemId)) {
      _selectedIds.remove(itemId);
    } else {
      _selectedIds.add(itemId);
    }
    _anchorId = itemId;
    _cursorId = itemId;
    _notify();
  }

  void selectRange(String targetId) {
    final visible = sortedItems;
    final fromId = _anchorId ?? targetId;
    final a = visible.indexWhere((i) => i.id == fromId);
    final b = visible.indexWhere((i) => i.id == targetId);
    if (a < 0 || b < 0) {
      selectSingle(targetId);
      return;
    }
    final lo = a < b ? a : b;
    final hi = a < b ? b : a;
    _selectedIds
      ..clear()
      ..addAll([for (var i = lo; i <= hi; i++) visible[i].id]);
    _cursorId = targetId;
    _notify();
  }

  void selectAll() {
    final visible = sortedItems;
    _selectedIds
      ..clear()
      ..addAll([for (final item in visible) item.id]);
    if (visible.isNotEmpty) {
      _anchorId ??= visible.first.id;
      _cursorId = visible.last.id;
    }
    _notify();
  }

  void clearSelection() {
    if (_selectedIds.isEmpty) return;
    _selectedIds.clear();
    _anchorId = null;
    _cursorId = null;
    _notify();
  }

  void moveCursor(int delta, {bool extend = false}) {
    final visible = sortedItems;
    if (visible.isEmpty) return;
    final currentIdx = _cursorId == null
        ? -1
        : visible.indexWhere((i) => i.id == _cursorId);
    final nextIdx = currentIdx < 0
        ? (delta > 0 ? 0 : visible.length - 1)
        : (currentIdx + delta).clamp(0, visible.length - 1);
    final target = visible[nextIdx];
    if (extend && _anchorId != null) {
      selectRange(target.id);
    } else {
      selectSingle(target.id);
    }
  }

  // ── Search ─────────────────────────────────────────────────────────────────

  Future<void> runSearch(String query, {bool? everywhere}) async {
    final trimmed = query.trim();
    _searchQuery = query;
    if (everywhere != null) _searchEverywhere = everywhere;
    if (trimmed.isEmpty) {
      _searchResults = null;
      _searching = false;
      _notify();
      return;
    }
    _searching = true;
    _error = null;
    _selectedIds.clear();
    _notify();
    try {
      final results = await client.search(
        query: trimmed,
        connection: _searchEverywhere ? null : _activeConnection,
        withinFolderId: _searchEverywhere ? null : _activeFolderId,
        everywhere: _searchEverywhere,
      );
      if (_disposed || _searchQuery.trim() != trimmed) return;
      _searchResults = results;
      _searching = false;
      _notify();
    } catch (e) {
      if (_disposed) return;
      _searching = false;
      _error = '$e';
      _notify();
    }
  }

  void clearSearch() {
    _searchQuery = '';
    _searchResults = null;
    _searching = false;
    _notify();
  }

  // ── QuickView ──────────────────────────────────────────────────────────────

  Future<void> openQuickView(FileItemDto item) async {
    _quickViewOpen = true;
    _notify();
    await _loadPreview(item);
  }

  void closeQuickView() {
    if (!_quickViewOpen) return;
    _quickViewOpen = false;
    _notify();
  }

  Future<void> toggleQuickView() async {
    if (_quickViewOpen) {
      closeQuickView();
      return;
    }
    final item = primarySelectedItem;
    if (item != null && !item.isFolder) {
      await openQuickView(item);
    }
  }

  Future<void> _loadPreview(FileItemDto item) async {
    final epoch = ++_previewEpoch;
    _previewLoading = true;
    _preview = null;
    _previewBytes = null;
    _notify();
    try {
      final p = await client.preview(
        connection: item.connection,
        itemId: item.id,
      );
      if (_disposed || epoch != _previewEpoch) return;
      _preview = p;
      if (p.isImage && p.contentUrl != null) {
        _previewBytes = await client.downloadBytes(p.contentUrl!);
      }
      if (_disposed || epoch != _previewEpoch) return;
      _previewLoading = false;
      _notify();
    } catch (e) {
      if (_disposed || epoch != _previewEpoch) return;
      _previewLoading = false;
      _preview = FilePreviewDto(
        connection: item.connection,
        itemId: item.id,
        name: item.name,
        kind: 'error',
        note: 'Preview failed: $e',
      );
      _notify();
    }
  }

  Future<void> savePreviewText(String content) async {
    final p = _preview;
    if (p == null) return;
    await client.writeText(
      connection: p.connection,
      parentFolderId: _activeFolderId,
      name: p.name,
      content: content,
      conflict: 'overwrite',
    );
    _statusMessage = 'Saved ${p.name}';
    _notify();
    await refresh();
  }

  // ── Mutations ──────────────────────────────────────────────────────────────

  Future<void> openItem(FileItemDto item) async {
    if (item.isFolder) {
      await browse(item.connection, folderId: item.id);
    } else {
      await openQuickView(item);
    }
  }

  Future<void> createFolder(String name) async {
    final conn = _activeConnection;
    final parentId = _activeFolderId;
    if (conn == null || name.trim().isEmpty) return;
    if (parentId == null || parentId.trim().isEmpty) {
      _statusMessage = 'Open a folder first to create items.';
      _notify();
      return;
    }
    await client.createFolder(
      connection: conn,
      parentFolderId: parentId,
      name: name.trim(),
    );
    _statusMessage = 'Created folder "${name.trim()}"';
    await refresh();
  }

  Future<void> createTextFile(String name, String content) async {
    final conn = _activeConnection;
    final parentId = _activeFolderId;
    if (conn == null || name.trim().isEmpty) return;
    if (parentId == null || parentId.trim().isEmpty) {
      _statusMessage = 'Open a folder first to create items.';
      _notify();
      return;
    }
    await client.writeText(
      connection: conn,
      parentFolderId: parentId,
      name: name.trim(),
      content: content,
    );
    _statusMessage = 'Created "${name.trim()}"';
    await refresh();
  }

  Future<void> renameItem(FileItemDto item, String newName) async {
    if (newName.trim().isEmpty || newName.trim() == item.name) return;
    await client.rename(
      connection: item.connection,
      itemId: item.id,
      newName: newName.trim(),
    );
    _statusMessage = 'Renamed to "${newName.trim()}"';
    await refresh();
  }

  void copySelected({required bool isMove}) {
    final item = primarySelectedItem;
    if (item == null) return;
    _clipboard = FilesClipboardEntry(
      connection: item.connection,
      item: item,
      isMove: isMove,
    );
    _statusMessage = isMove
        ? 'Cut "${item.name}" to clipboard'
        : 'Copied "${item.name}" to clipboard';
    _notify();
  }

  Future<void> paste() async {
    final clip = _clipboard;
    final destConn = _activeConnection;
    if (clip == null || destConn == null) return;
    await client.transfer(
      sourceConnection: clip.connection,
      sourceItemId: clip.item.id,
      destConnection: destConn,
      destFolderId: _activeFolderId,
      isMove: clip.isMove,
    );
    if (clip.isMove) _clipboard = null;
    _statusMessage = 'Pasted "${clip.item.name}"';
    await refresh();
  }

  Future<void> trashSelected() async {
    final targets = selectedItems;
    if (targets.isEmpty) return;
    for (final item in targets) {
      await client.trash(connection: item.connection, itemId: item.id);
    }
    _selectedIds.clear();
    _statusMessage = targets.length == 1
        ? 'Moved "${targets.first.name}" to Trash'
        : 'Moved ${targets.length} items to Trash';
    await refresh();
  }

  Future<void> uploadFile(
    String name,
    Uint8List bytes, {
    String? mimeType,
  }) async {
    if (!canCreateInCurrentFolder) {
      _statusMessage = 'Open a folder first to upload files.';
      _notify();
      return;
    }
    final ticketUrl = _uploadTicketBaseUrl;
    if (ticketUrl == null || ticketUrl.isEmpty) {
      throw StateError('Upload is not available for this location.');
    }
    await client.uploadBytes(
      uploadTicketBaseUrl: ticketUrl,
      name: name,
      bytes: bytes,
      mimeType: mimeType,
    );
    _statusMessage = 'Uploaded "$name"';
    await refresh();
  }

  Future<Uint8List?> downloadItem(FileItemDto item) async {
    final url = item.contentUrl;
    if (url == null || url.isEmpty) return null;
    return client.downloadBytes(url);
  }

  Future<void> cancelOperation(String operationId) async {
    await client.cancelOperation(operationId);
    await refresh();
  }
}
