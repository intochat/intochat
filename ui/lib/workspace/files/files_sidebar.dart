import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'files_browser_client.dart';
import 'files_workspace_controller.dart';

class FilesSidebar extends StatelessWidget {
  const FilesSidebar({
    super.key,
    required this.controller,
    required this.width,
    this.onOpenSettings,
  });

  final FilesWorkspaceController controller;
  final double width;
  final VoidCallback? onOpenSettings;

  IconData _iconForStorage(String kind) {
    final k = kind.toLowerCase();
    if (k.contains('drive') || k.contains('cloud') || k.contains('s3')) {
      return LucideIcons.cloud;
    }
    if (k.contains('local') || k.contains('computer') || k.contains('disk')) {
      return LucideIcons.hardDrive;
    }
    return LucideIcons.folderArchive;
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final storages = controller.storages;
    final activeConn = controller.activeConnection;
    final activeFolder = controller.activeFolderId;
    final topFolders = controller.sortedItems
        .where((i) => i.isFolder)
        .toList(growable: false);

    return Container(
      key: const ValueKey('files-sidebar'),
      width: width,
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        border: Border(right: BorderSide(color: c.borderHairline)),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Expanded(
            child: ListView(
              padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 10),
              children: [
                Padding(
                  padding: const EdgeInsets.fromLTRB(8, 2, 8, 6),
                  child: Text(
                    'LOCATIONS',
                    style: UiType.textStyle(
                      11.5,
                      weight: FontWeight.w600,
                      color: c.textMuted,
                    ),
                  ),
                ),
                if (storages.isEmpty)
                  Padding(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 8,
                      vertical: 6,
                    ),
                    child: Text(
                      'No storages connected',
                      style: UiType.textStyle(12.5, color: c.textMuted),
                    ),
                  )
                else
                  for (final storage in storages)
                    _StorageRow(
                      storage: storage,
                      icon: _iconForStorage(storage.kind),
                      selected:
                          storage.connection == activeConn &&
                          activeFolder == null &&
                          !controller.isSearchActive,
                      onTap: () => controller.browse(storage.connection),
                    ),
                if (activeConn != null && topFolders.isNotEmpty) ...[
                  const SizedBox(height: 14),
                  Padding(
                    padding: const EdgeInsets.fromLTRB(8, 2, 8, 6),
                    child: Text(
                      'FOLDERS',
                      style: UiType.textStyle(
                        11.5,
                        weight: FontWeight.w600,
                        color: c.textMuted,
                      ),
                    ),
                  ),
                  for (final folder in topFolders)
                    _FolderTreeBranch(
                      controller: controller,
                      folder: folder,
                      depth: 0,
                    ),
                ],
              ],
            ),
          ),
          Container(
            decoration: BoxDecoration(
              border: Border(top: BorderSide(color: c.borderHairline)),
            ),
            padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 6),
            child: NakedButton(
              key: const ValueKey('files-sidebar-settings'),
              enabled: onOpenSettings != null,
              onPressed: onOpenSettings,
              builder: (context, states, _) => Container(
                decoration: BoxDecoration(
                  color: states.isHovered
                      ? c.hoverOverlay
                      : UiColors.transparent,
                  borderRadius: BorderRadius.circular(tokens.xs),
                ),
                padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 7),
                child: Row(
                  children: [
                    Icon(LucideIcons.settings, size: 15, color: c.textMuted),
                    const SizedBox(width: 8),
                    Expanded(
                      child: Text(
                        'Storage Settings',
                        style: UiType.textStyle(
                          13,
                          weight: FontWeight.w500,
                          color: c.textBody,
                        ),
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ),
        ],
      ),
    );
  }
}

class _StorageRow extends StatelessWidget {
  const _StorageRow({
    required this.storage,
    required this.icon,
    required this.selected,
    required this.onTap,
  });

  final StorageSummaryDto storage;
  final IconData icon;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final fraction = storage.usageFraction;

    return Padding(
      padding: const EdgeInsets.only(bottom: 2),
      child: NakedButton(
        key: ValueKey('files-location:${storage.connection}'),
        onPressed: onTap,
        builder: (context, states, _) => Container(
          decoration: BoxDecoration(
            color: selected
                ? c.accentTint
                : states.isHovered
                ? c.hoverOverlay
                : UiColors.transparent,
            borderRadius: BorderRadius.circular(tokens.xs),
          ),
          padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 6),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Row(
                children: [
                  Icon(
                    icon,
                    size: 15,
                    color: selected ? c.accent : c.textMuted,
                  ),
                  const SizedBox(width: 8),
                  Expanded(
                    child: Text(
                      storage.label.isEmpty
                          ? storage.connection
                          : storage.label,
                      style: UiType.textStyle(
                        13,
                        weight: selected ? FontWeight.w600 : FontWeight.w500,
                        color: selected ? c.textStrong : c.textBody,
                      ),
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                    ),
                  ),
                  if (storage.error != null)
                    Icon(LucideIcons.triangleAlert, size: 13, color: c.error),
                ],
              ),
              if (fraction != null) ...[
                const SizedBox(height: 5),
                ClipRRect(
                  borderRadius: BorderRadius.circular(2),
                  child: SizedBox(
                    height: 3,
                    child: ColoredBox(
                      color: c.borderHairline,
                      child: Align(
                        alignment: Alignment.centerLeft,
                        child: FractionallySizedBox(
                          widthFactor: fraction.clamp(0.0, 1.0),
                          child: ColoredBox(
                            color: fraction > 0.9 ? c.error : c.accent,
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
              ],
            ],
          ),
        ),
      ),
    );
  }
}

class _FolderTreeBranch extends StatelessWidget {
  const _FolderTreeBranch({
    required this.controller,
    required this.folder,
    required this.depth,
  });

  final FilesWorkspaceController controller;
  final FileItemDto folder;
  final int depth;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final key = controller.treeKey(folder.connection, folder.id);
    final expanded = controller.expandedFolders.contains(key);
    final selected =
        controller.activeConnection == folder.connection &&
        controller.activeFolderId == folder.id;
    final children = expanded
        ? controller.childrenOf(key)
        : const <FileItemDto>[];

    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        NakedButton(
          onPressed: () =>
              controller.browse(folder.connection, folderId: folder.id),
          builder: (context, states, _) => Container(
            decoration: BoxDecoration(
              color: selected
                  ? c.accentTint
                  : states.isHovered
                  ? c.hoverOverlay
                  : UiColors.transparent,
              borderRadius: BorderRadius.circular(tokens.xs),
            ),
            padding: EdgeInsets.fromLTRB(6 + depth * 14.0, 4, 8, 4),
            child: Row(
              children: [
                GestureDetector(
                  behavior: HitTestBehavior.opaque,
                  onTap: () =>
                      controller.toggleTreeFolder(folder.connection, folder.id),
                  child: Padding(
                    padding: const EdgeInsets.all(2),
                    child: Icon(
                      expanded
                          ? LucideIcons.chevronDown
                          : LucideIcons.chevronRight,
                      size: 12,
                      color: c.textMuted,
                    ),
                  ),
                ),
                const SizedBox(width: 4),
                Icon(
                  LucideIcons.folder,
                  size: 14,
                  color: selected ? c.accent : c.textMuted,
                ),
                const SizedBox(width: 6),
                Expanded(
                  child: Text(
                    folder.name,
                    style: UiType.textStyle(
                      12.5,
                      weight: selected ? FontWeight.w600 : FontWeight.w500,
                      color: selected ? c.textStrong : c.textBody,
                    ),
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                  ),
                ),
              ],
            ),
          ),
        ),
        if (expanded && depth < 3)
          for (final child in children)
            _FolderTreeBranch(
              controller: controller,
              folder: child,
              depth: depth + 1,
            ),
      ],
    );
  }
}
