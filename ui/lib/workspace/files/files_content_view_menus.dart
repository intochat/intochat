part of 'files_content_view.dart';

class _ContextMenuItem extends StatelessWidget {
  const _ContextMenuItem({
    required this.icon,
    required this.label,
    required this.onTap,
  });

  final IconData icon;
  final String label;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return NakedButton(
      onPressed: onTap,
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
}

class _BackgroundMenuWrapper extends StatefulWidget {
  const _BackgroundMenuWrapper({
    required this.controller,
    required this.onNewFolder,
    required this.onNewTextFile,
    required this.onUpload,
    required this.child,
  });

  final FilesWorkspaceController controller;
  final VoidCallback onNewFolder;
  final VoidCallback onNewTextFile;
  final VoidCallback onUpload;
  final Widget child;

  @override
  State<_BackgroundMenuWrapper> createState() => _BackgroundMenuWrapperState();
}

class _BackgroundMenuWrapperState extends State<_BackgroundMenuWrapper> {
  final MenuController _menuCtrl = MenuController();

  @override
  Widget build(BuildContext context) {
    final ctrl = widget.controller;
    return UiPopover(
      controller: _menuCtrl,
      openOnTap: false,
      width: 190,
      padding: const EdgeInsets.symmetric(vertical: 4),
      trigger: GestureDetector(
        behavior: HitTestBehavior.translucent,
        onSecondaryTapDown: (details) =>
            _menuCtrl.open(position: details.localPosition),
        child: widget.child,
      ),
      popoverBuilder: (_) => Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          _ContextMenuItem(
            icon: LucideIcons.folderPlus,
            label: 'New Folder',
            onTap: () {
              _menuCtrl.close();
              widget.onNewFolder();
            },
          ),
          _ContextMenuItem(
            icon: LucideIcons.filePlus,
            label: 'New Text File',
            onTap: () {
              _menuCtrl.close();
              widget.onNewTextFile();
            },
          ),
          _ContextMenuItem(
            icon: LucideIcons.upload,
            label: 'Upload…',
            onTap: () {
              _menuCtrl.close();
              widget.onUpload();
            },
          ),
          if (ctrl.clipboard != null)
            _ContextMenuItem(
              icon: LucideIcons.clipboardPaste,
              label: 'Paste',
              onTap: () {
                _menuCtrl.close();
                ctrl.paste();
              },
            ),
          _ContextMenuItem(
            icon: ctrl.viewMode == FilesViewMode.list
                ? LucideIcons.layoutGrid
                : LucideIcons.list,
            label: ctrl.viewMode == FilesViewMode.list
                ? 'View as Grid'
                : 'View as List',
            onTap: () {
              _menuCtrl.close();
              ctrl.setViewMode(
                ctrl.viewMode == FilesViewMode.list
                    ? FilesViewMode.grid
                    : FilesViewMode.list,
              );
            },
          ),
        ],
      ),
    );
  }
}

class _ItemMenuWrapper extends StatefulWidget {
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
  State<_ItemMenuWrapper> createState() => _ItemMenuWrapperState();
}

class _ItemMenuWrapperState extends State<_ItemMenuWrapper> {
  final MenuController _menuCtrl = MenuController();

  Widget _action(IconData icon, String label, VoidCallback fn) =>
      _ContextMenuItem(
        icon: icon,
        label: label,
        onTap: () {
          _menuCtrl.close();
          fn();
        },
      );

  @override
  Widget build(BuildContext context) {
    final item = widget.item;
    final ctrl = widget.controller;
    return UiPopover(
      controller: _menuCtrl,
      openOnTap: false,
      width: 204,
      padding: const EdgeInsets.symmetric(vertical: 4),
      trigger: GestureDetector(
        behavior: HitTestBehavior.translucent,
        onSecondaryTapDown: (details) {
          if (!ctrl.selectedIds.contains(item.id)) {
            ctrl.selectSingle(item.id);
          }
          _menuCtrl.open(position: details.localPosition);
        },
        child: widget.child,
      ),
      popoverBuilder: (_) => Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          _action(
            LucideIcons.folderOpen,
            item.isFolder ? 'Open' : 'Quick View',
            widget.onOpen,
          ),
          _action(LucideIcons.pencil, 'Rename', widget.onRename),
          _action(LucideIcons.copy, 'Copy', () {
            ctrl.selectSingle(item.id);
            ctrl.copySelected(isMove: false);
          }),
          _action(LucideIcons.scissors, 'Move', () {
            ctrl.selectSingle(item.id);
            ctrl.copySelected(isMove: true);
          }),
          _action(
            LucideIcons.link,
            'Copy Display Path',
            () => Clipboard.setData(
              ClipboardData(text: item.displayPath ?? item.name),
            ),
          ),
          _action(
            LucideIcons.cpu,
            'Copy Neuron URI',
            () =>
                Clipboard.setData(ClipboardData(text: item.resolvedNeuronUri)),
          ),
          _action(LucideIcons.sparkles, 'Ask Ino', widget.onAskIno),
          if (!item.isFolder && item.contentUrl != null)
            _action(LucideIcons.download, 'Download', widget.onDownload),
          _action(LucideIcons.trash2, 'Move to Trash', widget.onTrash),
        ],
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
