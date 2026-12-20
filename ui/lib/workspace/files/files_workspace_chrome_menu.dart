part of 'files_workspace_chrome.dart';

class _SelectionActionsMenu extends StatefulWidget {
  const _SelectionActionsMenu({
    required this.controller,
    required this.selected,
    required this.studioRoute,
    required this.onRename,
    required this.onTrash,
    required this.onDownload,
    this.onAskIno,
    this.onOpenStudio,
  });

  final FilesWorkspaceController controller;
  final FileItemDto selected;
  final ArtCraftStudioRoute? studioRoute;
  final ValueChanged<FileItemDto> onRename;
  final VoidCallback onTrash;
  final ValueChanged<FileItemDto> onDownload;
  final ValueChanged<FileItemDto>? onAskIno;
  final void Function(String studioId, String documentPath)? onOpenStudio;

  @override
  State<_SelectionActionsMenu> createState() => _SelectionActionsMenuState();
}

class _SelectionActionsMenuState extends State<_SelectionActionsMenu> {
  final MenuController _menuCtrl = MenuController();

  Widget _item(
    UiColors c,
    IconData icon,
    String label,
    VoidCallback onTap, {
    Key? key,
  }) {
    return NakedButton(
      key: key,
      onPressed: () {
        _menuCtrl.close();
        onTap();
      },
      builder: (context, states, _) => Container(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 7),
        color: states.isHovered ? c.hoverOverlay : UiColors.transparent,
        child: Row(
          children: [
            Icon(icon, size: 15, color: c.textStrong),
            const SizedBox(width: 8),
            Expanded(
              child: Text(
                label,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: UiType.textStyle(13, color: c.textStrong),
              ),
            ),
          ],
        ),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final ctrl = widget.controller;
    final sel = widget.selected;
    final route = widget.studioRoute;
    return UiPopover(
      controller: _menuCtrl,
      openOnTap: false,
      width: 196,
      padding: const EdgeInsets.symmetric(vertical: 4),
      trigger: UiMixButton.preset(
        key: const ValueKey('files-selection-actions'),
        label: '${ctrl.selectedIds.length} selected',
        iconData: LucideIcons.ellipsis,
        style: UiMixButtonStyle.secondary,
        compact: true,
        allowEllipsis: false,
        onPressed: () =>
            _menuCtrl.isOpen ? _menuCtrl.close() : _menuCtrl.open(),
      ),
      popoverBuilder: (_) => Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          if (ctrl.selectedIds.length == 1 &&
              route != null &&
              widget.onOpenStudio != null)
            _item(
              c,
              LucideIcons.externalLink,
              'Edit in ${route.studioTitle}',
              () => widget.onOpenStudio!(
                route.studioId,
                ArtCraftFileRouting.documentPathOf(sel),
              ),
              key: ValueKey('files-menu-edit-${route.studioId}'),
            ),
          if (ctrl.selectedIds.length == 1)
            _item(c, LucideIcons.pencil, 'Rename', () => widget.onRename(sel)),
          _item(
            c,
            LucideIcons.copy,
            'Copy',
            () => ctrl.copySelected(isMove: false),
          ),
          _item(
            c,
            LucideIcons.scissors,
            'Move',
            () => ctrl.copySelected(isMove: true),
          ),
          if (ctrl.clipboard != null)
            _item(c, LucideIcons.clipboardPaste, 'Paste', ctrl.paste),
          if (!sel.isFolder && sel.contentUrl != null)
            _item(
              c,
              LucideIcons.download,
              'Download',
              () => widget.onDownload(sel),
            ),
          if (widget.onAskIno != null)
            _item(
              c,
              LucideIcons.sparkles,
              'Ask Ino',
              () => widget.onAskIno!(sel),
            ),
          _item(c, LucideIcons.trash2, 'Delete', widget.onTrash),
        ],
      ),
    );
  }
}
