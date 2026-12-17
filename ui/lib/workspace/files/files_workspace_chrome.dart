import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'artcraft_file_routing.dart';
import 'files_browser_client.dart';
import 'files_status_bar.dart';
import 'files_workspace_controller.dart';

export 'files_status_bar.dart';

/// Top navigation, breadcrumbs, search, and selection toolbar for Files.
class FilesWorkspaceToolbar extends StatelessWidget {
  const FilesWorkspaceToolbar({
    super.key,
    required this.controller,
    required this.searchController,
    required this.sidebarVisible,
    required this.onToggleSidebar,
    required this.onSearchChanged,
    required this.onRename,
    required this.onTrash,
    required this.onDownload,
    required this.onUpload,
    this.onAskIno,
    this.onOpenStudio,
  });

  final FilesWorkspaceController controller;
  final TextEditingController searchController;
  final bool sidebarVisible;
  final VoidCallback onToggleSidebar;
  final ValueChanged<String> onSearchChanged;
  final ValueChanged<FileItemDto> onRename;
  final VoidCallback onTrash;
  final ValueChanged<FileItemDto> onDownload;
  final VoidCallback onUpload;
  final ValueChanged<FileItemDto>? onAskIno;
  final void Function(String studioId, String documentPath)? onOpenStudio;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final selected = controller.primarySelectedItem;
    final hasSelection = controller.selectedIds.isNotEmpty;
    final storageLabel = controller.activeStorage?.label ?? 'Files';
    final studioRoute = selected != null && !selected.isFolder
        ? ArtCraftFileRouting.resolve(selected.name)
        : null;

    final navControls = Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        UiMixIconButton(
          key: const ValueKey('files-nav-sidebar'),
          icon: LucideIcons.panelLeft,
          tooltip: sidebarVisible ? 'Hide sidebar' : 'Show sidebar',
          onPressed: onToggleSidebar,
        ),
        UiMixIconButton(
          key: const ValueKey('files-nav-back'),
          icon: LucideIcons.chevronLeft,
          tooltip: 'Back',
          enabled: controller.canGoBack,
          onPressed: controller.canGoBack ? controller.goBack : null,
        ),
        UiMixIconButton(
          key: const ValueKey('files-nav-forward'),
          icon: LucideIcons.chevronRight,
          tooltip: 'Forward',
          enabled: controller.canGoForward,
          onPressed: controller.canGoForward ? controller.goForward : null,
        ),
        UiMixIconButton(
          key: const ValueKey('files-nav-up'),
          icon: LucideIcons.arrowUp,
          tooltip: 'Up',
          enabled: controller.canGoUp,
          onPressed: controller.canGoUp ? controller.goUp : null,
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
            isCurrent: controller.breadcrumbs.isEmpty,
            onTap: controller.activeConnection == null
                ? null
                : () => controller.browse(controller.activeConnection!),
          ),
          for (var i = 0; i < controller.breadcrumbs.length; i++) ...[
            Padding(
              padding: const EdgeInsets.symmetric(horizontal: 4),
              child: Icon(
                LucideIcons.chevronRight,
                size: 13,
                color: c.textSubtle,
              ),
            ),
            _BreadcrumbSegment(
              label: controller.breadcrumbs[i].name,
              isCurrent: i == controller.breadcrumbs.length - 1,
              onTap: i == controller.breadcrumbs.length - 1
                  ? null
                  : () => controller.browse(
                      controller.activeConnection!,
                      folderId: controller.breadcrumbs[i].id,
                    ),
            ),
          ],
        ],
      ),
    );

    Widget? selectionControl;
    if (hasSelection && selected != null) {
      selectionControl = _buildSelectionMenu(selected, studioRoute);
    } else if (controller.clipboard != null) {
      selectionControl = UiMixButton.preset(
        key: const ValueKey('files-paste-btn'),
        label: 'Paste',
        iconData: LucideIcons.clipboardPaste,
        style: UiMixButtonStyle.secondary,
        compact: true,
        allowEllipsis: false,
        onPressed: controller.paste,
      );
    }

    final searchBox = UiMixField(
      label: '',
      controller: searchController,
      placeholder: 'Search files…',
      leadingIcon: 'search',
      clearable: true,
      fieldKey: const ValueKey('files-search-input'),
      onChanged: onSearchChanged,
      onSubmitted: (v) => controller.runSearch(v),
    );

    final viewAndNew = FilesViewAndNewActions(
      controller: controller,
      onUpload: onUpload,
    );

    return LayoutBuilder(
      builder: (context, constraints) {
        if (constraints.maxWidth < 720) {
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
                    if (controller.isSearchActive) ...[
                      const SizedBox(width: 6),
                      _buildSearchScopeBtn(),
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
              if (controller.isSearchActive) ...[
                const SizedBox(width: 4),
                _buildSearchScopeBtn(),
              ],
              const SizedBox(width: 6),
              viewAndNew,
            ],
          ),
        );
      },
    );
  }

  Widget _buildSelectionMenu(
    FileItemDto selected,
    ArtCraftStudioRoute? studioRoute,
  ) {
    return MenuAnchor(
      builder: (context, menuCtrl, _) => UiMixButton.preset(
        key: const ValueKey('files-selection-actions'),
        label: '${controller.selectedIds.length} selected',
        iconData: LucideIcons.ellipsis,
        style: UiMixButtonStyle.secondary,
        compact: true,
        allowEllipsis: false,
        onPressed: () => menuCtrl.isOpen ? menuCtrl.close() : menuCtrl.open(),
      ),
      menuChildren: [
        if (controller.selectedIds.length == 1 &&
            studioRoute != null &&
            onOpenStudio != null)
          MenuItemButton(
            key: ValueKey('files-menu-edit-${studioRoute.studioId}'),
            leadingIcon: const Icon(LucideIcons.externalLink, size: 15),
            onPressed: () => onOpenStudio!(
              studioRoute.studioId,
              ArtCraftFileRouting.documentPathOf(selected),
            ),
            child: Text('Edit in ${studioRoute.studioTitle}'),
          ),
        if (controller.selectedIds.length == 1)
          MenuItemButton(
            leadingIcon: const Icon(LucideIcons.pencil, size: 15),
            onPressed: () => onRename(selected),
            child: const Text('Rename'),
          ),
        MenuItemButton(
          leadingIcon: const Icon(LucideIcons.copy, size: 15),
          onPressed: () => controller.copySelected(isMove: false),
          child: const Text('Copy'),
        ),
        MenuItemButton(
          leadingIcon: const Icon(LucideIcons.scissors, size: 15),
          onPressed: () => controller.copySelected(isMove: true),
          child: const Text('Move'),
        ),
        if (controller.clipboard != null)
          MenuItemButton(
            leadingIcon: const Icon(LucideIcons.clipboardPaste, size: 15),
            onPressed: controller.paste,
            child: const Text('Paste'),
          ),
        if (!selected.isFolder && selected.contentUrl != null)
          MenuItemButton(
            leadingIcon: const Icon(LucideIcons.download, size: 15),
            onPressed: () => onDownload(selected),
            child: const Text('Download'),
          ),
        if (onAskIno != null)
          MenuItemButton(
            leadingIcon: const Icon(LucideIcons.sparkles, size: 15),
            onPressed: () => onAskIno!(selected),
            child: const Text('Ask Ino'),
          ),
        MenuItemButton(
          leadingIcon: const Icon(LucideIcons.trash2, size: 15),
          onPressed: onTrash,
          child: const Text('Delete'),
        ),
      ],
    );
  }

  Widget _buildSearchScopeBtn() => UiMixButton.preset(
    key: const ValueKey('files-search-scope'),
    label: controller.searchEverywhere ? 'All' : 'Folder',
    style: UiMixButtonStyle.ghost,
    compact: true,
    onPressed: () => controller.runSearch(
      controller.searchQuery,
      everywhere: !controller.searchEverywhere,
    ),
  );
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
