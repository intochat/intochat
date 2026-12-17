import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../../src/chat/picked_file_bytes.dart';
import '../../src/composition/brain_session_controller.dart';
import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import 'artcraft_file_routing.dart';
import 'files_browser_client.dart';
import 'files_content_view.dart';
import 'files_quick_view.dart';
import 'files_sheets.dart';
import 'files_sidebar.dart';
import 'files_workspace_chrome.dart';
import 'files_workspace_controller.dart';

/// Native Flutter Files workspace (`DESIGN.md §15.2`).
class FilesWorkspaceWindow extends StatefulWidget {
  const FilesWorkspaceWindow({
    super.key,
    this.session,
    this.client,
    this.controller,
    this.onAskIno,
    this.onOpenSettings,
    this.onOpenStudio,
  }) : assert(
         session != null || client != null || controller != null,
         'Provide session, client, or controller.',
       );

  final BrainSessionController? session;
  final FilesBrowserClient? client;
  final FilesWorkspaceController? controller;
  final ValueChanged<FileItemDto>? onAskIno;
  final VoidCallback? onOpenSettings;
  final void Function(String studioId, String documentPath)? onOpenStudio;

  @override
  State<FilesWorkspaceWindow> createState() => _FilesWorkspaceWindowState();
}

class _FilesWorkspaceWindowState extends State<FilesWorkspaceWindow> {
  late final FilesWorkspaceController _controller;
  late final bool _ownsController;
  final _searchCtrl = TextEditingController();
  final _bodyFocus = FocusNode();
  bool _sidebarVisible = true;
  Timer? _searchDebounce;

  @override
  void initState() {
    super.initState();
    if (widget.controller != null) {
      _controller = widget.controller!;
      _ownsController = false;
    } else {
      final client =
          widget.client ?? BrainFilesBrowserClient(session: widget.session!);
      _controller = FilesWorkspaceController(client: client);
      _ownsController = true;
      unawaited(_controller.initialize());
    }
  }

  @override
  void dispose() {
    _searchDebounce?.cancel();
    _searchCtrl.dispose();
    _bodyFocus.dispose();
    if (_ownsController) {
      _controller.dispose();
    }
    super.dispose();
  }

  void _onSearchChanged(String value) {
    _searchDebounce?.cancel();
    if (value.trim().isEmpty) {
      _controller.clearSearch();
      return;
    }
    _searchDebounce = Timer(const Duration(milliseconds: 220), () {
      if (mounted) unawaited(_controller.runSearch(value));
    });
  }

  void _handleItemTap(FileItemDto item) {
    final kb = HardwareKeyboard.instance;
    if (kb.isMetaPressed || kb.isControlPressed) {
      _controller.toggleSelect(item.id);
    } else if (kb.isShiftPressed) {
      _controller.selectRange(item.id);
    } else {
      _controller.selectSingle(item.id);
    }
    _bodyFocus.requestFocus();
  }

  Future<void> _activateItem(FileItemDto item) async {
    if (!item.isFolder && widget.onOpenStudio != null) {
      final route = ArtCraftFileRouting.resolve(item.name);
      if (route != null && route.opensDirectlyOnActivate) {
        widget.onOpenStudio!(
          route.studioId,
          ArtCraftFileRouting.documentPathOf(item),
        );
        return;
      }
    }
    await _controller.openItem(item);
  }

  Future<void> _handleUpload() async {
    try {
      final picked = await OsFilePicker.pickFiles(context, withData: true);
      if (picked == null || picked.files.isEmpty) return;
      final file = picked.files.first;
      final bytes = file.bytes;
      if (bytes == null) return;
      await _controller.uploadFile(file.name, bytes);
    } catch (_) {
      if (mounted) {
        await showNewTextFileDialog(
          context,
          onCreate: _controller.createTextFile,
        );
      }
    }
  }

  Future<void> _handleRename(FileItemDto item) async {
    await showRenameDialog(
      context,
      currentName: item.name,
      onRename: (next) => _controller.renameItem(item, next),
    );
  }

  Future<void> _handleTrash([FileItemDto? explicitItem]) async {
    if (explicitItem != null &&
        !_controller.selectedIds.contains(explicitItem.id)) {
      _controller.selectSingle(explicitItem.id);
    }
    final items = _controller.selectedItems;
    if (items.isEmpty) return;
    await showTrashConfirmDialog(
      context,
      count: items.length,
      primaryName: items.first.name,
      onConfirm: _controller.trashSelected,
    );
  }

  Future<void> _handleDownload(FileItemDto item) async {
    await _controller.downloadItem(item);
  }

  @override
  Widget build(BuildContext context) {
    return ListenableBuilder(
      listenable: _controller,
      builder: (context, _) {
        final c = UiColors.of(context);
        return CallbackShortcuts(
          bindings: <ShortcutActivator, VoidCallback>{
            const SingleActivator(LogicalKeyboardKey.keyA, control: true):
                _controller.selectAll,
            const SingleActivator(LogicalKeyboardKey.keyA, meta: true):
                _controller.selectAll,
            const SingleActivator(LogicalKeyboardKey.arrowDown): () =>
                _controller.moveCursor(1),
            const SingleActivator(LogicalKeyboardKey.arrowUp): () =>
                _controller.moveCursor(-1),
            const SingleActivator(
              LogicalKeyboardKey.arrowDown,
              shift: true,
            ): () =>
                _controller.moveCursor(1, extend: true),
            const SingleActivator(
              LogicalKeyboardKey.arrowUp,
              shift: true,
            ): () =>
                _controller.moveCursor(-1, extend: true),
            const SingleActivator(LogicalKeyboardKey.enter): () {
              final item = _controller.primarySelectedItem;
              if (item != null) unawaited(_activateItem(item));
            },
            const SingleActivator(LogicalKeyboardKey.f2): () {
              final item = _controller.primarySelectedItem;
              if (item != null) unawaited(_handleRename(item));
            },
            const SingleActivator(LogicalKeyboardKey.delete): () =>
                unawaited(_handleTrash()),
            const SingleActivator(LogicalKeyboardKey.space): () =>
                unawaited(_controller.toggleQuickView()),
            const SingleActivator(LogicalKeyboardKey.escape): () {
              if (_controller.quickViewOpen) {
                _controller.closeQuickView();
              } else {
                _controller.clearSelection();
              }
            },
          },
          child: Focus(
            focusNode: _bodyFocus,
            child: Container(
              key: const ValueKey('files-workspace-window'),
              color: c.surfacePage,
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  FilesWorkspaceToolbar(
                    controller: _controller,
                    searchController: _searchCtrl,
                    sidebarVisible: _sidebarVisible,
                    onToggleSidebar: () =>
                        setState(() => _sidebarVisible = !_sidebarVisible),
                    onSearchChanged: _onSearchChanged,
                    onRename: (item) => unawaited(_handleRename(item)),
                    onTrash: () => unawaited(_handleTrash()),
                    onDownload: (item) => unawaited(_handleDownload(item)),
                    onUpload: () => unawaited(_handleUpload()),
                    onAskIno: widget.onAskIno,
                    onOpenStudio: widget.onOpenStudio,
                  ),
                  Expanded(child: _buildSplitBody(context)),
                  FilesWorkspaceStatusBar(controller: _controller),
                ],
              ),
            ),
          ),
        );
      },
    );
  }

  Widget _buildSplitBody(BuildContext context) {
    return LayoutBuilder(
      builder: (context, constraints) {
        final w = constraints.maxWidth;
        final showQuickView = _controller.quickViewOpen && w >= 560;

        final contentAndQuickView = Row(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Expanded(
              child: FilesContentView(
                controller: _controller,
                onItemTap: _handleItemTap,
                onItemDoubleTap: (item) => unawaited(_activateItem(item)),
                onNewFolder: () {
                  if (!_controller.canCreateInCurrentFolder) return;
                  unawaited(
                    showNewFolderDialog(
                      context,
                      onCreate: _controller.createFolder,
                    ),
                  );
                },
                onNewTextFile: () {
                  if (!_controller.canCreateInCurrentFolder) return;
                  unawaited(
                    showNewTextFileDialog(
                      context,
                      onCreate: _controller.createTextFile,
                    ),
                  );
                },
                onUpload: () {
                  if (!_controller.canCreateInCurrentFolder) return;
                  unawaited(_handleUpload());
                },
                onRename: (item) => unawaited(_handleRename(item)),
                onTrash: (item) => unawaited(_handleTrash(item)),
                onDownload: (item) => unawaited(_handleDownload(item)),
                onAskIno: (item) => widget.onAskIno?.call(item),
              ),
            ),
            if (showQuickView)
              FilesQuickViewPane(
                controller: _controller,
                width: w < 720 ? 280 : 340,
                onAskIno: widget.onAskIno,
                onDownload: _handleDownload,
                onOpenStudio: widget.onOpenStudio,
              ),
          ],
        );

        final stackedQuickView = _controller.quickViewOpen && w < 560
            ? Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Expanded(flex: 3, child: contentAndQuickView),
                  Expanded(
                    flex: 4,
                    child: FilesQuickViewPane(
                      controller: _controller,
                      width: w,
                      onAskIno: widget.onAskIno,
                      onDownload: _handleDownload,
                      onOpenStudio: widget.onOpenStudio,
                    ),
                  ),
                ],
              )
            : contentAndQuickView;

        if (!_sidebarVisible) return stackedQuickView;

        return UiSplitPane(
          collapseBreakpoint: 720,
          leadingExtent: 216,
          minLeadingExtent: 176,
          maxLeadingExtent: 320,
          gap: 4,
          extentStorageKey: 'files.sidebar.width',
          leading: FilesSidebar(
            controller: _controller,
            width: double.infinity,
            onOpenSettings: widget.onOpenSettings,
          ),
          trailing: stackedQuickView,
        );
      },
    );
  }
}
