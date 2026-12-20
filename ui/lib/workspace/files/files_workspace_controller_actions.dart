part of 'files_workspace_controller.dart';

extension FilesWorkspaceControllerActions on FilesWorkspaceController {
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
