import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'files_sheets.dart';
import 'files_workspace_controller.dart';

/// Bottom status bar for Files.
class FilesWorkspaceStatusBar extends StatelessWidget {
  const FilesWorkspaceStatusBar({super.key, required this.controller});

  final FilesWorkspaceController controller;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final total = controller.isSearchActive
        ? (controller.searchResults?.totalItems ?? 0)
        : controller.sortedItems.length;
    final selCount = controller.selectedIds.length;
    final leftText = selCount > 0
        ? '$total ${total == 1 ? 'item' : 'items'} · $selCount selected'
        : '$total ${total == 1 ? 'item' : 'items'}';
    final quota = controller.activeStorage?.quotaSummary;
    final activeOps = controller.activeOperations;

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
                  showOperationsDialog(context, controller: controller),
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

/// View-mode toggle + Quick View toggle + New menu button cluster for Files.
class FilesViewAndNewActions extends StatelessWidget {
  const FilesViewAndNewActions({
    super.key,
    required this.controller,
    required this.onUpload,
  });

  final FilesWorkspaceController controller;
  final VoidCallback onUpload;

  @override
  Widget build(BuildContext context) {
    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        UiMixIconButton(
          key: const ValueKey('files-view-toggle'),
          icon: controller.viewMode == FilesViewMode.list
              ? LucideIcons.layoutGrid
              : LucideIcons.list,
          tooltip: controller.viewMode == FilesViewMode.list
              ? 'Switch to Grid view'
              : 'Switch to List view',
          onPressed: () => controller.setViewMode(
            controller.viewMode == FilesViewMode.list
                ? FilesViewMode.grid
                : FilesViewMode.list,
          ),
        ),
        UiMixIconButton(
          key: const ValueKey('files-quick-view-toggle'),
          icon: LucideIcons.panelRight,
          tooltip: controller.quickViewOpen ? 'Close Quick View' : 'Quick View',
          onPressed: controller.toggleQuickView,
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
            enabled: controller.canCreateInCurrentFolder,
            onPressed: controller.canCreateInCurrentFolder
                ? () => menuCtrl.isOpen ? menuCtrl.close() : menuCtrl.open()
                : null,
          ),
          menuChildren: [
            MenuItemButton(
              key: const ValueKey('files-menu-new-folder'),
              leadingIcon: const Icon(LucideIcons.folderPlus, size: 15),
              onPressed: controller.canCreateInCurrentFolder
                  ? () => showNewFolderDialog(
                      context,
                      onCreate: controller.createFolder,
                    )
                  : null,
              child: const Text('New Folder'),
            ),
            MenuItemButton(
              key: const ValueKey('files-menu-new-text'),
              leadingIcon: const Icon(LucideIcons.filePlus, size: 15),
              onPressed: controller.canCreateInCurrentFolder
                  ? () => showNewTextFileDialog(
                      context,
                      onCreate: controller.createTextFile,
                    )
                  : null,
              child: const Text('New Text File'),
            ),
            MenuItemButton(
              key: const ValueKey('files-menu-upload'),
              leadingIcon: const Icon(LucideIcons.upload, size: 15),
              onPressed: controller.canCreateInCurrentFolder ? onUpload : null,
              child: const Text('Upload…'),
            ),
          ],
        ),
      ],
    );
  }
}
