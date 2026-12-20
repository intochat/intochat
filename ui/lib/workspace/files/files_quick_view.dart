import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_shadows.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'artcraft_file_routing.dart';
import 'files_browser_client.dart';
import 'files_quick_view_parts.dart';
import 'files_workspace_controller.dart';

class FilesQuickViewPane extends StatefulWidget {
  const FilesQuickViewPane({
    super.key,
    required this.controller,
    this.width = 320,
    this.onAskIno,
    this.onDownload,
    this.onOpenStudio,
  });

  final FilesWorkspaceController controller;
  final double width;
  final ValueChanged<FileItemDto>? onAskIno;
  final ValueChanged<FileItemDto>? onDownload;
  final void Function(String studioId, String documentPath)? onOpenStudio;

  @override
  State<FilesQuickViewPane> createState() => _FilesQuickViewPaneState();
}

enum _QuickViewTextMode { edit, preview }

class _FilesQuickViewPaneState extends State<FilesQuickViewPane> {
  final _editCtrl = TextEditingController();
  final _editFocusNode = FocusNode();
  String? _loadedItemId;
  bool _dirty = false;
  bool _saving = false;
  _QuickViewTextMode _textMode = _QuickViewTextMode.edit;

  @override
  void dispose() {
    _editCtrl.dispose();
    _editFocusNode.dispose();
    super.dispose();
  }

  void _syncPreviewText(FilePreviewDto? preview) {
    if (preview == null) return;
    if (_loadedItemId != preview.itemId) {
      _loadedItemId = preview.itemId;
      _editCtrl.text = preview.textContent ?? '';
      _dirty = false;
      _textMode = preview.editable
          ? _QuickViewTextMode.edit
          : _QuickViewTextMode.preview;
    }
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final item = widget.controller.primarySelectedItem;
    final preview = widget.controller.preview;
    final loading = widget.controller.previewLoading;
    final bytes = widget.controller.previewBytes;
    _syncPreviewText(preview);

    final title = preview?.name ?? item?.name ?? 'Quick View';
    final meta = item != null
        ? '${item.typeLabel} · ${formatByteSize(item.sizeBytes)}'
        : '';
    final studioRoute = item != null && !item.isFolder
        ? ArtCraftFileRouting.resolve(item.name)
        : null;

    return Container(
      key: const ValueKey('files-quick-view'),
      width: widget.width,
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        border: Border(left: BorderSide(color: c.borderHairline)),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Container(
            height: 48,
            padding: const EdgeInsets.symmetric(horizontal: 12),
            decoration: BoxDecoration(
              color: c.surfaceCard,
              border: Border(bottom: BorderSide(color: c.borderHairline)),
            ),
            child: Row(
              children: [
                Expanded(
                  child: Column(
                    mainAxisAlignment: MainAxisAlignment.center,
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        title,
                        style: UiType.textStyle(
                          13.5,
                          weight: FontWeight.w600,
                          color: c.textStrong,
                        ),
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                      ),
                      if (meta.isNotEmpty)
                        Text(
                          meta,
                          style: UiType.textStyle(
                            11.5,
                            color: c.textMuted,
                            tnum: true,
                          ),
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                        ),
                    ],
                  ),
                ),
                UiMixIconButton(
                  key: const ValueKey('files-quick-view-close'),
                  icon: LucideIcons.x,
                  tooltip: 'Close Quick View',
                  onPressed: widget.controller.closeQuickView,
                ),
              ],
            ),
          ),
          Expanded(
            child: loading
                ? const Center(
                    child: UiLottie(
                      asset: 'assets/lottie/loading_orbit.json',
                      width: 48,
                      height: 48,
                      fallbackIcon: 'file',
                      semanticsLabel: 'Loading file preview',
                    ),
                  )
                : ListView(
                    padding: const EdgeInsets.all(12),
                    children: [
                      if (preview != null &&
                          preview.isImage &&
                          bytes != null) ...[
                        Container(
                          padding: const EdgeInsets.all(8),
                          decoration: BoxDecoration(
                            color: c.surfaceCard,
                            borderRadius: BorderRadius.circular(tokens.card),
                            border: Border.all(color: c.borderHairline),
                            boxShadow: UiShadows.sm(c),
                          ),
                          child: ClipRRect(
                            borderRadius: BorderRadius.circular(tokens.xs),
                            child: Image.memory(bytes, fit: BoxFit.contain),
                          ),
                        ),
                        const SizedBox(height: 12),
                      ] else if (preview?.textContent != null) ...[
                        if (preview!.editable)
                          Padding(
                            padding: const EdgeInsets.only(bottom: 8),
                            child: Align(
                              alignment: Alignment.centerLeft,
                              child: UiSegmentedControl<_QuickViewTextMode>(
                                compact: true,
                                value: _textMode,
                                onChanged: (mode) =>
                                    setState(() => _textMode = mode),
                                options: const [
                                  UiSegmentedOption(
                                    value: _QuickViewTextMode.edit,
                                    label: 'Edit',
                                    icon: LucideIcons.pencil,
                                  ),
                                  UiSegmentedOption(
                                    value: _QuickViewTextMode.preview,
                                    label: 'Preview',
                                    icon: LucideIcons.eye,
                                  ),
                                ],
                              ),
                            ),
                          ),
                        if (preview.editable &&
                            _textMode == _QuickViewTextMode.edit)
                          _buildEditableSurface(c, tokens, title)
                        else
                          QuickViewReadOnlyTextSurface(
                            fileName: title,
                            text: preview.editable
                                ? _editCtrl.text
                                : preview.textContent!,
                          ),
                        const SizedBox(height: 12),
                      ] else if (preview?.note != null) ...[
                        Container(
                          padding: const EdgeInsets.all(12),
                          decoration: BoxDecoration(
                            color: c.surfaceCard,
                            borderRadius: BorderRadius.circular(tokens.card),
                            border: Border.all(color: c.borderHairline),
                          ),
                          child: Text(
                            preview!.note!,
                            style: UiType.textStyle(13, color: c.textMuted),
                          ),
                        ),
                        const SizedBox(height: 12),
                      ],
                      if (item != null)
                        QuickViewMetadataAndActions(
                          item: item,
                          studioRoute: studioRoute,
                          onAskIno: widget.onAskIno,
                          onDownload: widget.onDownload,
                          onOpenStudio: widget.onOpenStudio,
                        ),
                    ],
                  ),
          ),
        ],
      ),
    );
  }

  Widget _buildEditableSurface(UiColors c, UiTokens tokens, String title) {
    return Container(
      padding: const EdgeInsets.all(12),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(tokens.card),
        border: Border.all(color: c.borderHairline),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          EditableText(
            key: const ValueKey('files-quick-view-editor'),
            controller: _editCtrl,
            focusNode: _editFocusNode,
            maxLines: 12,
            style: isQuickViewCodeFile(title)
                ? UiType.codeStyle(12.5, color: c.textBody)
                : UiType.textStyle(13, color: c.textBody, height: 1.5),
            cursorColor: c.accent,
            backgroundCursorColor: c.surfaceSunk,
            selectionColor: c.accent.withValues(alpha: 0.25),
            onChanged: (_) {
              if (!_dirty) setState(() => _dirty = true);
            },
          ),
          if (_dirty) ...[
            const SizedBox(height: 8),
            Align(
              alignment: Alignment.centerRight,
              child: UiMixButton.preset(
                key: const ValueKey('files-quick-view-save'),
                label: _saving ? 'Saving…' : 'Save',
                style: UiMixButtonStyle.primary,
                compact: true,
                allowEllipsis: false,
                enabled: !_saving,
                onPressed: () async {
                  setState(() => _saving = true);
                  try {
                    await widget.controller.savePreviewText(_editCtrl.text);
                    if (mounted) {
                      setState(() {
                        _saving = false;
                        _dirty = false;
                      });
                    }
                  } catch (_) {
                    if (mounted) setState(() => _saving = false);
                  }
                },
              ),
            ),
          ],
        ],
      ),
    );
  }
}
