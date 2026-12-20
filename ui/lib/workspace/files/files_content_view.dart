import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_svg/flutter_svg.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../src/core/friendly_error_formatter.dart';
import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'files_browser_client.dart';
import 'files_workspace_controller.dart';

part 'files_content_view_items.dart';
part 'files_content_view_menus.dart';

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
    return _BackgroundMenuWrapper(
      controller: controller,
      onNewFolder: onNewFolder,
      onNewTextFile: onNewTextFile,
      onUpload: onUpload,
      child: Container(color: c.surface, child: _buildBody(context)),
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
