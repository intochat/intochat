import 'dart:async';

import 'package:flutter/foundation.dart';

import 'files_browser_client.dart';

part 'files_workspace_controller_navigation.dart';
part 'files_workspace_controller_actions.dart';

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
}
