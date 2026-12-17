import 'dart:async';

import '../../src/chat/picked_file_bytes.dart';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/composition/brain_session_controller.dart';
import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'files_browser_client.dart';
import 'files_content_view.dart';
import 'files_quick_view.dart';
import 'files_sheets.dart';
import 'files_sidebar.dart';
import 'files_workspace_controller.dart';

class _SelectAllIntent extends Intent {
  const _SelectAllIntent();
}

class _MoveCursorIntent extends Intent {
  const _MoveCursorIntent(this.delta, {this.extend = false});
  final int delta;
  final bool extend;
}

class _OpenSelectedIntent extends Intent {
  const _OpenSelectedIntent();
}

class _RenameSelectedIntent extends Intent {
  const _RenameSelectedIntent();
}

class _TrashSelectedIntent extends Intent {
  const _TrashSelectedIntent();
}

class _ToggleQuickViewIntent extends Intent {
  const _ToggleQuickViewIntent();
}

class _EscapeIntent extends Intent {
  const _EscapeIntent();
}

/// Native Flutter Files workspace (`DESIGN.md §15.2`).
class FilesWorkspaceWindow extends StatefulWidget {
  const FilesWorkspaceWindow({
    super.key,
    this.session,
    this.client,
    this.controller,
    this.onAskIno,
    this.onOpenSettings,
  }) : assert(
         session != null || client != null || controller != null,
         'Provide session, client, or controller.',
       );

  final BrainSessionController? session;
  final FilesBrowserClient? client;
  final FilesWorkspaceController? controller;
  final ValueChanged<FileItemDto>? onAskIno;
  final VoidCallback? onOpenSettings;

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
        return Shortcuts(
          shortcuts: const <ShortcutActivator, Intent>{
            SingleActivator(LogicalKeyboardKey.keyA, control: true):
                _SelectAllIntent(),
            SingleActivator(LogicalKeyboardKey.keyA, meta: true):
                _SelectAllIntent(),
            SingleActivator(LogicalKeyboardKey.arrowDown): _MoveCursorIntent(1),
            SingleActivator(LogicalKeyboardKey.arrowUp): _MoveCursorIntent(-1),
            SingleActivator(LogicalKeyboardKey.arrowDown, shift: true):
                _MoveCursorIntent(1, extend: true),
            SingleActivator(LogicalKeyboardKey.arrowUp, shift: true):
                _MoveCursorIntent(-1, extend: true),
            SingleActivator(LogicalKeyboardKey.enter): _OpenSelectedIntent(),
            SingleActivator(LogicalKeyboardKey.f2): _RenameSelectedIntent(),
            SingleActivator(LogicalKeyboardKey.delete): _TrashSelectedIntent(),
            SingleActivator(LogicalKeyboardKey.space): _ToggleQuickViewIntent(),
            SingleActivator(LogicalKeyboardKey.escape): _EscapeIntent(),
          },
          child: Actions(
            actions: <Type, Action<Intent>>{
              _SelectAllIntent: CallbackAction<_SelectAllIntent>(
                onInvoke: (_) {
                  _controller.selectAll();
                  return null;
                },
              ),
              _MoveCursorIntent: CallbackAction<_MoveCursorIntent>(
                onInvoke: (intent) {
                  _controller.moveCursor(intent.delta, extend: intent.extend);
                  return null;
                },
              ),
              _OpenSelectedIntent: CallbackAction<_OpenSelectedIntent>(
                onInvoke: (_) {
                  final item = _controller.primarySelectedItem;
                  if (item != null) unawaited(_controller.openItem(item));
                  return null;
                },
              ),
              _RenameSelectedIntent: CallbackAction<_RenameSelectedIntent>(
                onInvoke: (_) {
                  final item = _controller.primarySelectedItem;
                  if (item != null) unawaited(_handleRename(item));
                  return null;
                },
              ),
              _TrashSelectedIntent: CallbackAction<_TrashSelectedIntent>(
                onInvoke: (_) {
                  unawaited(_handleTrash());
                  return null;
                },
              ),
              _ToggleQuickViewIntent: CallbackAction<_ToggleQuickViewIntent>(
                onInvoke: (_) {
                  unawaited(_controller.toggleQuickView());
                  return null;
                },
              ),
              _EscapeIntent: CallbackAction<_EscapeIntent>(
                onInvoke: (_) {
                  if (_controller.quickViewOpen) {
                    _controller.closeQuickView();
                  } else {
                    _controller.clearSelection();
                  }
                  return null;
                },
              ),
            },
            child: Focus(
              focusNode: _bodyFocus,
              child: Container(
                key: const ValueKey('files-workspace-window'),
                color: c.surfacePage,
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    _buildToolbar(context),
                    Expanded(
                      child: LayoutBuilder(
                        builder: (context, constraints) {
                          final w = constraints.maxWidth;
                          final showQuickView =
                              _controller.quickViewOpen && w >= 560;

                          final contentAndQuickView = Row(
                            crossAxisAlignment: CrossAxisAlignment.stretch,
                            children: [
                              Expanded(
                                child: FilesContentView(
                                  controller: _controller,
                                  onItemTap: _handleItemTap,
                                  onItemDoubleTap: (item) =>
                                      unawaited(_controller.openItem(item)),
                                  onNewFolder: () {
                                    if (!_controller.canCreateInCurrentFolder) {
                                      return;
                                    }
                                    unawaited(
                                      showNewFolderDialog(
                                        context,
                                        onCreate: _controller.createFolder,
                                      ),
                                    );
                                  },
                                  onNewTextFile: () {
                                    if (!_controller.canCreateInCurrentFolder) {
                                      return;
                                    }
                                    unawaited(
                                      showNewTextFileDialog(
                                        context,
                                        onCreate: _controller.createTextFile,
                                      ),
                                    );
                                  },
                                  onUpload: () {
                                    if (!_controller.canCreateInCurrentFolder) {
                                      return;
                                    }
                                    unawaited(_handleUpload());
                                  },
                                  onRename: (item) =>
                                      unawaited(_handleRename(item)),
                                  onTrash: (item) =>
                                      unawaited(_handleTrash(item)),
                                  onDownload: (item) =>
                                      unawaited(_handleDownload(item)),
                                  onAskIno: (item) =>
                                      widget.onAskIno?.call(item),
                                ),
                              ),
                              if (showQuickView)
                                FilesQuickViewPane(
                                  controller: _controller,
                                  width: w < 720 ? 280 : 340,
                                  onAskIno: widget.onAskIno,
                                  onDownload: _handleDownload,
                                ),
                            ],
                          );

                          final stackedQuickView =
                              _controller.quickViewOpen && w < 560
                              ? Column(
                                  crossAxisAlignment:
                                      CrossAxisAlignment.stretch,
                                  children: [
                                    Expanded(
                                      flex: 3,
                                      child: contentAndQuickView,
                                    ),
                                    Expanded(
                                      flex: 4,
                                      child: FilesQuickViewPane(
                                        controller: _controller,
                                        width: w,
                                        onAskIno: widget.onAskIno,
                                        onDownload: _handleDownload,
                                      ),
                                    ),
                                  ],
                                )
                              : contentAndQuickView;

                          if (!_sidebarVisible) {
                            return stackedQuickView;
                          }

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
                      ),
                    ),
                    _buildStatusBar(context),
                  ],
                ),
              ),
            ),
          ),
        );
      },
    );
  }

  Widget _buildToolbar(BuildContext context) {
    final c = UiColors.of(context);
    final selected = _controller.primarySelectedItem;
    final hasSelection = _controller.selectedIds.isNotEmpty;
    final storageLabel = _controller.activeStorage?.label ?? 'Files';

    final navControls = Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        UiMixIconButton(
          key: const ValueKey('files-nav-sidebar'),
          icon: LucideIcons.panelLeft,
          tooltip: _sidebarVisible ? 'Hide sidebar' : 'Show sidebar',
          onPressed: () => setState(() => _sidebarVisible = !_sidebarVisible),
        ),
        UiMixIconButton(
          key: const ValueKey('files-nav-back'),
          icon: LucideIcons.chevronLeft,
          tooltip: 'Back',
          enabled: _controller.canGoBack,
          onPressed: _controller.canGoBack ? _controller.goBack : null,
        ),
        UiMixIconButton(
          key: const ValueKey('files-nav-forward'),
          icon: LucideIcons.chevronRight,
          tooltip: 'Forward',
          enabled: _controller.canGoForward,
          onPressed: _controller.canGoForward ? _controller.goForward : null,
        ),
        UiMixIconButton(
          key: const ValueKey('files-nav-up'),
          icon: LucideIcons.arrowUp,
          tooltip: 'Up',
          enabled: _controller.canGoUp,
          onPressed: _controller.canGoUp ? _controller.goUp : null,
        ),
      ],
    );

    final breadcrumbs = SingleChildScrollView(
      key: const ValueKey('files-breadcrumbs'),
      scrollDirection: Axis.horizontal,
      reverse: true,
      child: Row(
        children: [
          _BreadcrumbSegment(
            label: storageLabel,
            isCurrent: _controller.breadcrumbs.isEmpty,
            onTap: _controller.activeConnection == null
                ? null
                : () => _controller.browse(_controller.activeConnection!),
          ),
          for (var i = 0; i < _controller.breadcrumbs.length; i++) ...[
            Padding(
              padding: const EdgeInsets.symmetric(horizontal: 4),
              child: Icon(
                LucideIcons.chevronRight,
                size: 13,
                color: c.textSubtle,
              ),
            ),
            _BreadcrumbSegment(
              label: _controller.breadcrumbs[i].name,
              isCurrent: i == _controller.breadcrumbs.length - 1,
              onTap: i == _controller.breadcrumbs.length - 1
                  ? null
                  : () => _controller.browse(
                      _controller.activeConnection!,
                      folderId: _controller.breadcrumbs[i].id,
                    ),
            ),
          ],
        ],
      ),
    );

    Widget? selectionControl;
    if (hasSelection && selected != null) {
      selectionControl = MenuAnchor(
        builder: (context, menuCtrl, _) => UiMixButton.preset(
          key: const ValueKey('files-selection-actions'),
          label: '${_controller.selectedIds.length} selected',
          iconData: LucideIcons.ellipsis,
          style: UiMixButtonStyle.secondary,
          compact: true,
          allowEllipsis: false,
          onPressed: () => menuCtrl.isOpen ? menuCtrl.close() : menuCtrl.open(),
        ),
        menuChildren: [
          if (_controller.selectedIds.length == 1)
            MenuItemButton(
              leadingIcon: const Icon(LucideIcons.pencil, size: 15),
              onPressed: () => _handleRename(selected),
              child: const Text('Rename'),
            ),
          MenuItemButton(
            leadingIcon: const Icon(LucideIcons.copy, size: 15),
            onPressed: () => _controller.copySelected(isMove: false),
            child: const Text('Copy'),
          ),
          MenuItemButton(
            leadingIcon: const Icon(LucideIcons.scissors, size: 15),
            onPressed: () => _controller.copySelected(isMove: true),
            child: const Text('Move'),
          ),
          if (_controller.clipboard != null)
            MenuItemButton(
              leadingIcon: const Icon(LucideIcons.clipboardPaste, size: 15),
              onPressed: _controller.paste,
              child: const Text('Paste'),
            ),
          if (!selected.isFolder && selected.contentUrl != null)
            MenuItemButton(
              leadingIcon: const Icon(LucideIcons.download, size: 15),
              onPressed: () => _handleDownload(selected),
              child: const Text('Download'),
            ),
          if (widget.onAskIno != null)
            MenuItemButton(
              leadingIcon: const Icon(LucideIcons.sparkles, size: 15),
              onPressed: () => widget.onAskIno!(selected),
              child: const Text('Ask Ino'),
            ),
          MenuItemButton(
            leadingIcon: const Icon(LucideIcons.trash2, size: 15),
            onPressed: _handleTrash,
            child: const Text('Delete'),
          ),
        ],
      );
    } else if (_controller.clipboard != null) {
      selectionControl = UiMixButton.preset(
        key: const ValueKey('files-paste-btn'),
        label: 'Paste',
        iconData: LucideIcons.clipboardPaste,
        style: UiMixButtonStyle.secondary,
        compact: true,
        allowEllipsis: false,
        onPressed: _controller.paste,
      );
    }

    final searchBox = UiMixField(
      label: '',
      controller: _searchCtrl,
      placeholder: 'Search files…',
      leadingIcon: 'search',
      clearable: true,
      fieldKey: const ValueKey('files-search-input'),
      onChanged: _onSearchChanged,
      onSubmitted: (v) => _controller.runSearch(v),
    );

    final viewAndNew = Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        UiMixIconButton(
          key: const ValueKey('files-view-toggle'),
          icon: _controller.viewMode == FilesViewMode.list
              ? LucideIcons.layoutGrid
              : LucideIcons.list,
          tooltip: _controller.viewMode == FilesViewMode.list
              ? 'Switch to Grid view'
              : 'Switch to List view',
          onPressed: () => _controller.setViewMode(
            _controller.viewMode == FilesViewMode.list
                ? FilesViewMode.grid
                : FilesViewMode.list,
          ),
        ),
        UiMixIconButton(
          key: const ValueKey('files-quick-view-toggle'),
          icon: LucideIcons.panelRight,
          tooltip: _controller.quickViewOpen
              ? 'Close Quick View'
              : 'Quick View',
          onPressed: _controller.toggleQuickView,
        ),
        const SizedBox(width: 4),
        MenuAnchor(
          builder: (context, menuCtrl, _) => UiMixButton.preset(
            key: const ValueKey('files-new-menu'),
            label: 'New',
            iconData: LucideIcons.plus,
            style: UiMixButtonStyle.primary,
            compact: true,
            allowEllipsis: false,
            enabled: _controller.canCreateInCurrentFolder,
            onPressed: _controller.canCreateInCurrentFolder
                ? () => menuCtrl.isOpen ? menuCtrl.close() : menuCtrl.open()
                : null,
          ),
          menuChildren: [
            MenuItemButton(
              key: const ValueKey('files-menu-new-folder'),
              leadingIcon: const Icon(LucideIcons.folderPlus, size: 15),
              onPressed: _controller.canCreateInCurrentFolder
                  ? () => showNewFolderDialog(
                      context,
                      onCreate: _controller.createFolder,
                    )
                  : null,
              child: const Text('New Folder'),
            ),
            MenuItemButton(
              key: const ValueKey('files-menu-new-text'),
              leadingIcon: const Icon(LucideIcons.filePlus, size: 15),
              onPressed: _controller.canCreateInCurrentFolder
                  ? () => showNewTextFileDialog(
                      context,
                      onCreate: _controller.createTextFile,
                    )
                  : null,
              child: const Text('New Text File'),
            ),
            MenuItemButton(
              key: const ValueKey('files-menu-upload'),
              leadingIcon: const Icon(LucideIcons.upload, size: 15),
              onPressed: _controller.canCreateInCurrentFolder
                  ? _handleUpload
                  : null,
              child: const Text('Upload…'),
            ),
          ],
        ),
      ],
    );

    return LayoutBuilder(
      builder: (context, constraints) {
        final compact = constraints.maxWidth < 720;
        if (compact) {
          return Container(
            key: const ValueKey('files-toolbar'),
            padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
            decoration: BoxDecoration(
              color: c.surfaceCard,
              border: Border(bottom: BorderSide(color: c.borderHairline)),
            ),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Row(
                  children: [
                    navControls,
                    const SizedBox(width: 6),
                    Expanded(child: breadcrumbs),
                    const SizedBox(width: 6),
                    viewAndNew,
                  ],
                ),
                const SizedBox(height: 8),
                Row(
                  children: [
                    Expanded(child: searchBox),
                    if (_controller.isSearchActive) ...[
                      const SizedBox(width: 6),
                      UiMixButton.preset(
                        key: const ValueKey('files-search-scope'),
                        label: _controller.searchEverywhere ? 'All' : 'Folder',
                        style: UiMixButtonStyle.ghost,
                        compact: true,
                        onPressed: () => _controller.runSearch(
                          _controller.searchQuery,
                          everywhere: !_controller.searchEverywhere,
                        ),
                      ),
                    ],
                    if (selectionControl != null) ...[
                      const SizedBox(width: 6),
                      selectionControl,
                    ],
                  ],
                ),
              ],
            ),
          );
        }

        return Container(
          key: const ValueKey('files-toolbar'),
          height: 52,
          padding: const EdgeInsets.symmetric(horizontal: 10),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            border: Border(bottom: BorderSide(color: c.borderHairline)),
          ),
          child: Row(
            children: [
              navControls,
              const SizedBox(width: 8),
              Expanded(child: breadcrumbs),
              const SizedBox(width: 8),
              if (selectionControl != null) ...[
                selectionControl,
                const SizedBox(width: 6),
              ],
              SizedBox(width: 184, child: searchBox),
              if (_controller.isSearchActive) ...[
                const SizedBox(width: 4),
                UiMixButton.preset(
                  key: const ValueKey('files-search-scope'),
                  label: _controller.searchEverywhere ? 'All' : 'Folder',
                  style: UiMixButtonStyle.ghost,
                  compact: true,
                  tooltip: _controller.searchEverywhere
                      ? 'Searching all storages'
                      : 'Searching current folder',
                  onPressed: () => _controller.runSearch(
                    _controller.searchQuery,
                    everywhere: !_controller.searchEverywhere,
                  ),
                ),
              ],
              const SizedBox(width: 6),
              viewAndNew,
            ],
          ),
        );
      },
    );
  }

  Widget _buildStatusBar(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final total = _controller.isSearchActive
        ? (_controller.searchResults?.totalItems ?? 0)
        : _controller.sortedItems.length;
    final selCount = _controller.selectedIds.length;
    final leftText = selCount > 0
        ? '$total ${total == 1 ? 'item' : 'items'} · $selCount selected'
        : '$total ${total == 1 ? 'item' : 'items'}';
    final quota = _controller.activeStorage?.quotaSummary;
    final activeOps = _controller.activeOperations;

    return Container(
      key: const ValueKey('files-status-bar'),
      height: 28,
      padding: const EdgeInsets.symmetric(horizontal: 12),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        border: Border(top: BorderSide(color: c.borderHairline)),
      ),
      child: Row(
        children: [
          Text(
            leftText,
            style: UiType.textStyle(12, color: c.textMuted, tnum: true),
          ),
          const Spacer(),
          if (activeOps.isNotEmpty) ...[
            GestureDetector(
              key: const ValueKey('files-ops-pill'),
              onTap: () =>
                  showOperationsDialog(context, controller: _controller),
              child: Container(
                padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
                decoration: BoxDecoration(
                  color: c.accentTint,
                  borderRadius: BorderRadius.circular(tokens.pill),
                ),
                child: Text(
                  '${activeOps.length} running',
                  style: UiType.textStyle(
                    11.5,
                    weight: FontWeight.w600,
                    color: c.accent,
                    tnum: true,
                  ),
                ),
              ),
            ),
            const SizedBox(width: 10),
          ],
          if (quota != null)
            Text(
              quota,
              style: UiType.textStyle(12, color: c.textMuted, tnum: true),
            ),
        ],
      ),
    );
  }
}

class _BreadcrumbSegment extends StatelessWidget {
  const _BreadcrumbSegment({
    required this.label,
    required this.isCurrent,
    this.onTap,
  });

  final String label;
  final bool isCurrent;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final text = Padding(
      padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 3),
      child: Text(
        label,
        style: UiType.textStyle(
          isCurrent ? 14 : 13.5,
          weight: isCurrent ? FontWeight.w700 : FontWeight.w500,
          color: isCurrent ? c.textStrong : c.textMuted,
        ),
      ),
    );
    if (onTap == null) return text;
    return InkWell(
      borderRadius: BorderRadius.circular(tokens.xs),
      onTap: onTap,
      child: text,
    );
  }
}
