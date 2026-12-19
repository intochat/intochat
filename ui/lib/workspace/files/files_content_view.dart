import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_svg/flutter_svg.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/core/friendly_error_formatter.dart';
import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'files_browser_client.dart';
import 'files_workspace_controller.dart';

IconData iconForFileItem(FileItemDto item) {
  if (item.isFolder) return LucideIcons.folder;
  return switch (item.extension) {
    'md' || 'txt' || 'rtf' => LucideIcons.fileText,
    'dart' ||
    'cs' ||
    'ts' ||
    'js' ||
    'json' ||
    'yaml' ||
    'yml' ||
    'py' => LucideIcons.fileCode,
    'png' || 'jpg' || 'jpeg' || 'gif' || 'webp' || 'svg' => LucideIcons.image,
    'mp3' || 'wav' || 'ogg' || 'm4a' => LucideIcons.music,
    'mp4' || 'mov' || 'webm' => LucideIcons.video,
    'zip' || 'tar' || 'gz' || '7z' => LucideIcons.fileArchive,
    'pdf' => LucideIcons.fileSpreadsheet,
    _ => LucideIcons.file,
  };
}

String _formatDate(DateTime? dt) {
  if (dt == null) return '—';
  final local = dt.toLocal();
  final y = local.year.toString().padLeft(4, '0');
  final m = local.month.toString().padLeft(2, '0');
  final d = local.day.toString().padLeft(2, '0');
  return '$y-$m-$d';
}

/// Virtualized file canvas (`DESIGN.md §15.2`):
/// - List mode: pinned `30px` sortable column header + `SliverFixedExtentList.builder` (`itemExtent: 32`)
/// - Grid mode: `SliverGrid.builder` (`112×132` tiles)
/// - Search mode: results grouped by storage
/// - Single clean empty state when 0 items
/// - Right-click `MenuAnchor` context menus for items and background
class FilesContentView extends StatelessWidget {
  const FilesContentView({
    super.key,
    required this.controller,
    required this.onItemTap,
    required this.onItemDoubleTap,
    required this.onNewFolder,
    required this.onNewTextFile,
    required this.onUpload,
    required this.onRename,
    required this.onTrash,
    required this.onDownload,
    required this.onAskIno,
  });

  final FilesWorkspaceController controller;
  final ValueChanged<FileItemDto> onItemTap;
  final ValueChanged<FileItemDto> onItemDoubleTap;
  final VoidCallback onNewFolder;
  final VoidCallback onNewTextFile;
  final VoidCallback onUpload;
  final ValueChanged<FileItemDto> onRename;
  final ValueChanged<FileItemDto> onTrash;
  final ValueChanged<FileItemDto> onDownload;
  final ValueChanged<FileItemDto> onAskIno;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);

    return MenuAnchor(
      menuChildren: [
        MenuItemButton(
          leadingIcon: const Icon(LucideIcons.folderPlus, size: 15),
          onPressed: onNewFolder,
          child: const Text('New Folder'),
        ),
        MenuItemButton(
          leadingIcon: const Icon(LucideIcons.filePlus, size: 15),
          onPressed: onNewTextFile,
          child: const Text('New Text File'),
        ),
        MenuItemButton(
          leadingIcon: const Icon(LucideIcons.upload, size: 15),
          onPressed: onUpload,
          child: const Text('Upload…'),
        ),
        if (controller.clipboard != null)
          MenuItemButton(
            leadingIcon: const Icon(LucideIcons.clipboardPaste, size: 15),
            onPressed: controller.paste,
            child: const Text('Paste'),
          ),
        MenuItemButton(
          leadingIcon: Icon(
            controller.viewMode == FilesViewMode.list
                ? LucideIcons.layoutGrid
                : LucideIcons.list,
            size: 15,
          ),
          onPressed: () => controller.setViewMode(
            controller.viewMode == FilesViewMode.list
                ? FilesViewMode.grid
                : FilesViewMode.list,
          ),
          child: Text(
            controller.viewMode == FilesViewMode.list
                ? 'View as Grid'
                : 'View as List',
          ),
        ),
      ],
      builder: (context, bgMenuCtrl, child) => GestureDetector(
        behavior: HitTestBehavior.translucent,
        onSecondaryTapDown: (details) {
          bgMenuCtrl.open(position: details.localPosition);
        },
        child: Container(color: c.surface, child: _buildBody(context)),
      ),
    );
  }

  Widget _buildBody(BuildContext context) {
    if (controller.loading || controller.searching) {
      return Center(
        key: const ValueKey('files-loading'),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            const UiLottie(
              asset: 'assets/lottie/loading_orbit.json',
              width: 52,
              height: 52,
              fallbackIcon: 'folder',
              semanticsLabel: 'Loading files',
            ),
            const SizedBox(height: 8),
            Text(
              controller.searching ? 'Searching files…' : 'Loading files…',
              style: UiType.textStyle(
                13,
                color: UiColors.of(context).textMuted,
              ),
            ),
          ],
        ),
      );
    }

    if (controller.error != null) {
      return Center(
        child: Padding(
          padding: const EdgeInsets.all(20),
          child: UiErrorBoundaryCard(
            key: const ValueKey('files-error-state'),
            title: 'Unable to load files',
            message: FriendlyErrorFormatter.format(
              controller.error!,
              action: 'load files',
            ).summary,
            detail: controller.error,
            onRetry: controller.refresh,
          ),
        ),
      );
    }

    if (controller.isSearchActive) {
      return _buildSearchResults(context);
    }

    final items = controller.sortedItems;
    if (items.isEmpty) {
      final hasStorage = controller.activeConnection != null;
      return _EmptyState(
        illustrationAsset: 'assets/illustrations/empty_files.svg',
        icon: LucideIcons.folderOpen,
        title: hasStorage ? 'This folder is empty' : 'No storage connected',
        body: hasStorage
            ? 'Create a folder, write a text file, or upload files to get started.'
            : 'Connect a storage provider in Settings to browse your files.',
        actionLabel: hasStorage ? 'New Folder' : null,
        onAction: hasStorage ? onNewFolder : null,
      );
    }

    if (controller.viewMode == FilesViewMode.grid) {
      return _buildGrid(context, items);
    }
    return _buildList(context, items);
  }

  Widget _buildList(BuildContext context, List<FileItemDto> items) {
    return CustomScrollView(
      key: const ValueKey('files-list-view'),
      slivers: [
        SliverPersistentHeader(
          pinned: true,
          delegate: _ListHeaderDelegate(
            sortField: controller.sortField,
            ascending: controller.sortAscending,
            onSort: controller.setSort,
          ),
        ),
        SliverFixedExtentList.builder(
          itemExtent: 32,
          itemCount: items.length,
          itemBuilder: (context, index) {
            final item = items[index];
            final selected = controller.selectedIds.contains(item.id);
            return _ItemMenuWrapper(
              item: item,
              controller: controller,
              onOpen: () => onItemDoubleTap(item),
              onRename: () => onRename(item),
              onTrash: () => onTrash(item),
              onDownload: () => onDownload(item),
              onAskIno: () => onAskIno(item),
              child: _FileListRow(
                item: item,
                index: index,
                selected: selected,
                onTap: () => onItemTap(item),
                onDoubleTap: () => onItemDoubleTap(item),
              ),
            );
          },
        ),
        if (controller.nextCursor != null)
          SliverToBoxAdapter(
            child: Padding(
              padding: const EdgeInsets.symmetric(vertical: 10),
              child: Center(
                child: UiMixButton.preset(
                  label: 'Load more',
                  style: UiMixButtonStyle.secondary,
                  compact: true,
                  onPressed: controller.loadMore,
                ),
              ),
            ),
          ),
      ],
    );
  }

  Widget _buildGrid(BuildContext context, List<FileItemDto> items) {
    return CustomScrollView(
      key: const ValueKey('files-grid-view'),
      slivers: [
        SliverPadding(
          padding: const EdgeInsets.all(14),
          sliver: SliverGrid.builder(
            gridDelegate: const SliverGridDelegateWithMaxCrossAxisExtent(
              maxCrossAxisExtent: 124,
              mainAxisExtent: 132,
              crossAxisSpacing: 10,
              mainAxisSpacing: 10,
            ),
            itemCount: items.length,
            itemBuilder: (context, index) {
              final item = items[index];
              final selected = controller.selectedIds.contains(item.id);
              return _ItemMenuWrapper(
                item: item,
                controller: controller,
                onOpen: () => onItemDoubleTap(item),
                onRename: () => onRename(item),
                onTrash: () => onTrash(item),
                onDownload: () => onDownload(item),
                onAskIno: () => onAskIno(item),
                child: _FileGridTile(
                  item: item,
                  selected: selected,
                  onTap: () => onItemTap(item),
                  onDoubleTap: () => onItemDoubleTap(item),
                ),
              );
            },
          ),
        ),
      ],
    );
  }

  Widget _buildSearchResults(BuildContext context) {
    final c = UiColors.of(context);
    final results = controller.searchResults;
    if (results == null || results.totalItems == 0) {
      return _EmptyState(
        icon: LucideIcons.searchX,
        title: 'No matches for "${controller.searchQuery.trim()}"',
        body: controller.searchEverywhere
            ? 'Try a different search term.'
            : 'Try searching across all storages.',
        actionLabel: controller.searchEverywhere ? null : 'Search all storages',
        onAction: controller.searchEverywhere
            ? null
            : () => controller.runSearch(
                controller.searchQuery,
                everywhere: true,
              ),
      );
    }

    return CustomScrollView(
      key: const ValueKey('files-search-results'),
      slivers: [
        for (final group in results.groups)
          if (group.items.isNotEmpty) ...[
            SliverToBoxAdapter(
              child: Container(
                padding: const EdgeInsets.fromLTRB(14, 10, 14, 6),
                color: c.surfaceSunk,
                child: Text(
                  '${group.label.isEmpty ? group.connection : group.label} (${group.items.length})',
                  style: UiType.textStyle(
                    11.5,
                    weight: FontWeight.w600,
                    color: c.textMuted,
                  ),
                ),
              ),
            ),
            SliverFixedExtentList.builder(
              itemExtent: 32,
              itemCount: group.items.length,
              itemBuilder: (context, index) {
                final item = group.items[index];
                final selected = controller.selectedIds.contains(item.id);
                return _ItemMenuWrapper(
                  item: item,
                  controller: controller,
                  onOpen: () => onItemDoubleTap(item),
                  onRename: () => onRename(item),
                  onTrash: () => onTrash(item),
                  onDownload: () => onDownload(item),
                  onAskIno: () => onAskIno(item),
                  child: _FileListRow(
                    item: item,
                    index: index,
                    selected: selected,
                    onTap: () => onItemTap(item),
                    onDoubleTap: () => onItemDoubleTap(item),
                  ),
                );
              },
            ),
          ],
      ],
    );
  }
}

class _ListHeaderDelegate extends SliverPersistentHeaderDelegate {
  const _ListHeaderDelegate({
    required this.sortField,
    required this.ascending,
    required this.onSort,
  });

  final FilesSortField sortField;
  final bool ascending;
  final ValueChanged<FilesSortField> onSort;

  @override
  double get minExtent => 30;

  @override
  double get maxExtent => 30;

  @override
  bool shouldRebuild(_ListHeaderDelegate old) =>
      old.sortField != sortField || old.ascending != ascending;

  @override
  Widget build(
    BuildContext context,
    double shrinkOffset,
    bool overlapsContent,
  ) {
    final c = UiColors.of(context);
    Widget col(
      String label,
      FilesSortField field, {
      int flex = 1,
      double? width,
      TextAlign align = TextAlign.left,
    }) {
      final active = sortField == field;
      final content = GestureDetector(
        behavior: HitTestBehavior.opaque,
        onTap: () => onSort(field),
        child: Row(
          mainAxisAlignment: align == TextAlign.right
              ? MainAxisAlignment.end
              : MainAxisAlignment.start,
          children: [
            Flexible(
              child: Text(
                label,
                style: UiType.textStyle(
                  12,
                  weight: active ? FontWeight.w600 : FontWeight.w500,
                  color: active ? c.textStrong : c.textMuted,
                ),
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
              ),
            ),
            if (active) ...[
              const SizedBox(width: 3),
              Icon(
                ascending ? LucideIcons.chevronUp : LucideIcons.chevronDown,
                size: 12,
                color: c.textStrong,
              ),
            ],
          ],
        ),
      );
      if (width != null) return SizedBox(width: width, child: content);
      return Expanded(flex: flex, child: content);
    }

    return Container(
      height: 30,
      padding: const EdgeInsets.symmetric(horizontal: 14),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        border: Border(bottom: BorderSide(color: c.borderHairline)),
      ),
      child: LayoutBuilder(
        builder: (context, constraints) {
          final w = constraints.maxWidth;
          final showType = w >= 420;
          final showModified = w >= 360;
          final showSize = w >= 260;
          return Row(
            children: [
              col('Name', FilesSortField.name, flex: 4),
              if (showType) col('Type', FilesSortField.type, width: 78),
              if (showSize)
                col(
                  'Size',
                  FilesSortField.size,
                  width: 84,
                  align: TextAlign.right,
                ),
              if (showModified) ...[
                const SizedBox(width: 14),
                col('Modified', FilesSortField.modified, width: 96),
              ],
            ],
          );
        },
      ),
    );
  }
}

class _FileListRow extends StatelessWidget {
  const _FileListRow({
    required this.item,
    required this.index,
    required this.selected,
    required this.onTap,
    required this.onDoubleTap,
  });

  final FileItemDto item;
  final int index;
  final bool selected;
  final VoidCallback onTap;
  final VoidCallback onDoubleTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final bg = selected
        ? c.accent
        : index.isOdd
        ? c.surfaceSunk.withValues(alpha: 0.45)
        : Colors.transparent;
    final fg = selected ? c.onAccent : c.textStrong;
    final metaFg = selected ? c.onAccent.withValues(alpha: 0.85) : c.textMuted;

    return GestureDetector(
      key: ValueKey('files-row:${item.id}'),
      behavior: HitTestBehavior.opaque,
      onTap: onTap,
      onDoubleTap: onDoubleTap,
      child: Container(
        height: 32,
        padding: const EdgeInsets.symmetric(horizontal: 14),
        color: bg,
        child: LayoutBuilder(
          builder: (context, constraints) {
            final w = constraints.maxWidth;
            final showType = w >= 420;
            final showModified = w >= 360;
            final showSize = w >= 260;
            return Row(
              children: [
                Expanded(
                  flex: 4,
                  child: Row(
                    children: [
                      Icon(
                        iconForFileItem(item),
                        size: 17,
                        color: selected
                            ? c.onAccent
                            : (item.isFolder ? c.accent : c.textMuted),
                      ),
                      const SizedBox(width: 8),
                      Expanded(
                        child: Text(
                          item.name,
                          style: UiType.textStyle(
                            13.5,
                            weight: FontWeight.w500,
                            color: fg,
                          ),
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                        ),
                      ),
                    ],
                  ),
                ),
                if (showType)
                  SizedBox(
                    width: 78,
                    child: Text(
                      item.typeLabel,
                      style: UiType.textStyle(13, color: metaFg),
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                    ),
                  ),
                if (showSize)
                  SizedBox(
                    width: 84,
                    child: Text(
                      item.isFolder ? '—' : formatByteSize(item.sizeBytes),
                      textAlign: TextAlign.right,
                      style: UiType.textStyle(13, color: metaFg, tnum: true),
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                    ),
                  ),
                if (showModified) ...[
                  const SizedBox(width: 14),
                  SizedBox(
                    width: 96,
                    child: Text(
                      _formatDate(item.modifiedAt),
                      style: UiType.textStyle(13, color: metaFg, tnum: true),
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                    ),
                  ),
                ],
              ],
            );
          },
        ),
      ),
    );
  }
}

class _FileGridTile extends StatelessWidget {
  const _FileGridTile({
    required this.item,
    required this.selected,
    required this.onTap,
    required this.onDoubleTap,
  });

  final FileItemDto item;
  final bool selected;
  final VoidCallback onTap;
  final VoidCallback onDoubleTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return GestureDetector(
      key: ValueKey('files-tile:${item.id}'),
      onTap: onTap,
      onDoubleTap: onDoubleTap,
      child: Container(
        padding: const EdgeInsets.all(10),
        decoration: BoxDecoration(
          color: selected ? c.accentTint : c.surfaceCard,
          borderRadius: BorderRadius.circular(tokens.card),
          border: Border.all(
            color: selected ? c.accent : c.borderHairline,
            width: selected ? 1.5 : 1,
          ),
        ),
        child: Column(
          mainAxisAlignment: MainAxisAlignment.center,
          children: [
            Icon(
              iconForFileItem(item),
              size: 34,
              color: item.isFolder ? c.accent : c.textMuted,
            ),
            const SizedBox(height: 10),
            Text(
              item.name,
              textAlign: TextAlign.center,
              style: UiType.textStyle(
                12.5,
                weight: FontWeight.w600,
                color: c.textStrong,
              ),
              maxLines: 2,
              overflow: TextOverflow.ellipsis,
            ),
          ],
        ),
      ),
    );
  }
}

class _ItemMenuWrapper extends StatelessWidget {
  const _ItemMenuWrapper({
    required this.item,
    required this.controller,
    required this.onOpen,
    required this.onRename,
    required this.onTrash,
    required this.onDownload,
    required this.onAskIno,
    required this.child,
  });

  final FileItemDto item;
  final FilesWorkspaceController controller;
  final VoidCallback onOpen;
  final VoidCallback onRename;
  final VoidCallback onTrash;
  final VoidCallback onDownload;
  final VoidCallback onAskIno;
  final Widget child;

  @override
  Widget build(BuildContext context) {
    return MenuAnchor(
      menuChildren: [
        MenuItemButton(
          leadingIcon: const Icon(LucideIcons.folderOpen, size: 15),
          onPressed: onOpen,
          child: Text(item.isFolder ? 'Open' : 'Quick View'),
        ),
        MenuItemButton(
          leadingIcon: const Icon(LucideIcons.pencil, size: 15),
          onPressed: onRename,
          child: const Text('Rename'),
        ),
        MenuItemButton(
          leadingIcon: const Icon(LucideIcons.copy, size: 15),
          onPressed: () {
            controller.selectSingle(item.id);
            controller.copySelected(isMove: false);
          },
          child: const Text('Copy'),
        ),
        MenuItemButton(
          leadingIcon: const Icon(LucideIcons.scissors, size: 15),
          onPressed: () {
            controller.selectSingle(item.id);
            controller.copySelected(isMove: true);
          },
          child: const Text('Move'),
        ),
        MenuItemButton(
          leadingIcon: const Icon(LucideIcons.link, size: 15),
          onPressed: () => Clipboard.setData(
            ClipboardData(text: item.displayPath ?? item.name),
          ),
          child: const Text('Copy Display Path'),
        ),
        MenuItemButton(
          leadingIcon: const Icon(LucideIcons.cpu, size: 15),
          onPressed: () =>
              Clipboard.setData(ClipboardData(text: item.resolvedNeuronUri)),
          child: const Text('Copy Neuron URI'),
        ),
        MenuItemButton(
          leadingIcon: const Icon(LucideIcons.sparkles, size: 15),
          onPressed: onAskIno,
          child: const Text('Ask Ino'),
        ),
        if (!item.isFolder && item.contentUrl != null)
          MenuItemButton(
            leadingIcon: const Icon(LucideIcons.download, size: 15),
            onPressed: onDownload,
            child: const Text('Download'),
          ),
        MenuItemButton(
          leadingIcon: const Icon(LucideIcons.trash2, size: 15),
          onPressed: onTrash,
          child: const Text('Move to Trash'),
        ),
      ],
      builder: (context, menuCtrl, _) => GestureDetector(
        behavior: HitTestBehavior.translucent,
        onSecondaryTapDown: (details) {
          if (!controller.selectedIds.contains(item.id)) {
            controller.selectSingle(item.id);
          }
          menuCtrl.open(position: details.localPosition);
        },
        child: child,
      ),
    );
  }
}

class _EmptyState extends StatelessWidget {
  const _EmptyState({
    required this.icon,
    required this.title,
    required this.body,
    this.illustrationAsset,
    this.actionLabel,
    this.onAction,
  });

  final IconData icon;
  final String title;
  final String body;
  final String? illustrationAsset;
  final String? actionLabel;
  final VoidCallback? onAction;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Center(
      key: const ValueKey('files-empty-state'),
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 360),
        child: Padding(
          padding: const EdgeInsets.all(24),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              if (illustrationAsset != null)
                SvgPicture.asset(
                  illustrationAsset!,
                  width: 168,
                  height: 112,
                  semanticsLabel: title,
                )
              else
                Container(
                  width: 56,
                  height: 56,
                  decoration: BoxDecoration(
                    color: c.surfaceSunk,
                    borderRadius: BorderRadius.circular(tokens.card),
                    border: Border.all(color: c.borderHairline),
                  ),
                  child: Icon(icon, size: 24, color: c.textMuted),
                ),
              const SizedBox(height: 14),
              Text(
                title,
                textAlign: TextAlign.center,
                style: UiType.textStyle(
                  15,
                  weight: FontWeight.w600,
                  color: c.textStrong,
                ),
              ),
              const SizedBox(height: 6),
              Text(
                body,
                textAlign: TextAlign.center,
                style: UiType.textStyle(14, color: c.textMuted, height: 1.45),
              ),
              if (actionLabel != null && onAction != null) ...[
                const SizedBox(height: 16),
                UiMixButton.preset(
                  label: actionLabel!,
                  style: UiMixButtonStyle.primary,
                  compact: true,
                  allowEllipsis: false,
                  onPressed: onAction,
                ),
              ],
            ],
          ),
        ),
      ),
    );
  }
}
