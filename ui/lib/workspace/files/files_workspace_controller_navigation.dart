part of 'files_workspace_controller.dart';

extension FilesWorkspaceControllerNavigation on FilesWorkspaceController {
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
}
