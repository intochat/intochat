import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'files_sheets.dart';
import 'files_workspace_controller.dart';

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

class FilesViewAndNewActions extends StatefulWidget {
  const FilesViewAndNewActions({
    super.key,
    required this.controller,
    required this.onUpload,
  });

  final FilesWorkspaceController controller;
  final VoidCallback onUpload;

  @override
  State<FilesViewAndNewActions> createState() => _FilesViewAndNewActionsState();
}

class _FilesViewAndNewActionsState extends State<FilesViewAndNewActions> {
  final MenuController _menuCtrl = MenuController();

  @override
  Widget build(BuildContext context) {
    final controller = widget.controller;
    final c = UiColors.of(context);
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
        UiPopover(
          controller: _menuCtrl,
          openOnTap: false,
          width: 176,
          padding: const EdgeInsets.symmetric(vertical: 4),
          trigger: UiMixButton.preset(
            key: const ValueKey('files-new-menu'),
            label: 'New',
            iconData: LucideIcons.plus,
            style: UiMixButtonStyle.primary,
            compact: true,
            allowEllipsis: false,
            enabled: controller.canCreateInCurrentFolder,
            onPressed: controller.canCreateInCurrentFolder
                ? () => _menuCtrl.isOpen ? _menuCtrl.close() : _menuCtrl.open()
                : null,
          ),
          popoverBuilder: (popCtx) => Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              _NewMenuRow(
                key: const ValueKey('files-menu-new-folder'),
                icon: LucideIcons.folderPlus,
                label: 'New Folder',
                color: c.textStrong,
                hoverColor: c.hoverOverlay,
                onTap: controller.canCreateInCurrentFolder
                    ? () {
                        _menuCtrl.close();
                        showNewFolderDialog(
                          context,
                          onCreate: controller.createFolder,
                        );
                      }
                    : null,
              ),
              _NewMenuRow(
                key: const ValueKey('files-menu-new-text'),
                icon: LucideIcons.filePlus,
                label: 'New Text File',
                color: c.textStrong,
                hoverColor: c.hoverOverlay,
                onTap: controller.canCreateInCurrentFolder
                    ? () {
                        _menuCtrl.close();
                        showNewTextFileDialog(
                          context,
                          onCreate: controller.createTextFile,
                        );
                      }
                    : null,
              ),
              _NewMenuRow(
                key: const ValueKey('files-menu-upload'),
                icon: LucideIcons.upload,
                label: 'Upload…',
                color: c.textStrong,
                hoverColor: c.hoverOverlay,
                onTap: controller.canCreateInCurrentFolder
                    ? () {
                        _menuCtrl.close();
                        widget.onUpload();
                      }
                    : null,
              ),
            ],
          ),
        ),
      ],
    );
  }
}

class _NewMenuRow extends StatelessWidget {
  const _NewMenuRow({
    super.key,
    required this.icon,
    required this.label,
    required this.color,
    required this.hoverColor,
    this.onTap,
  });

  final IconData icon;
  final String label;
  final Color color;
  final Color hoverColor;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    return NakedButton(
      enabled: onTap != null,
      onPressed: onTap,
      builder: (context, states, _) => Container(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 7),
        color: states.isHovered ? hoverColor : UiColors.transparent,
        child: Row(
          children: [
            Icon(icon, size: 15, color: color),
            const SizedBox(width: 8),
            Expanded(
              child: Text(
                label,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: UiType.textStyle(13, color: color),
              ),
            ),
          ],
        ),
      ),
    );
  }
}
