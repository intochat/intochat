import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/primitives/button.dart';
import '../../src/primitives/icon_button.dart';
import '../../src/theme/ui_colors.dart';
import '../../src/theme/ui_theme.dart';
import '../../src/theme/ui_tokens.dart';
import 'files_browser_client.dart';
import 'files_workspace_controller.dart';

/// Collapsible QuickView right inspector pane (`DESIGN.md §15.2`):
/// - `48px` header with filename + meta + close button
/// - Body on `surfaceSunk` with text/code/markdown/image preview
/// - Optional inline Save for editable text files
/// - Compact metadata rows + `Ask Ino`, `Copy Display Path`, `Copy Neuron URI`, `Download`
class FilesQuickViewPane extends StatefulWidget {
  const FilesQuickViewPane({
    super.key,
    required this.controller,
    this.width = 320,
    this.onAskIno,
    this.onDownload,
  });

  final FilesWorkspaceController controller;
  final double width;
  final ValueChanged<FileItemDto>? onAskIno;
  final ValueChanged<FileItemDto>? onDownload;

  @override
  State<FilesQuickViewPane> createState() => _FilesQuickViewPaneState();
}

class _FilesQuickViewPaneState extends State<FilesQuickViewPane> {
  final _editCtrl = TextEditingController();
  String? _loadedItemId;
  bool _dirty = false;
  bool _saving = false;

  @override
  void dispose() {
    _editCtrl.dispose();
    super.dispose();
  }

  void _syncPreviewText(FilePreviewDto? preview) {
    if (preview == null) return;
    if (_loadedItemId != preview.itemId) {
      _loadedItemId = preview.itemId;
      _editCtrl.text = preview.textContent ?? '';
      _dirty = false;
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
                ? const Center(child: CircularProgressIndicator(strokeWidth: 2))
                : ListView(
                    padding: const EdgeInsets.all(12),
                    children: [
                      if (preview != null &&
                          preview.isImage &&
                          bytes != null) ...[
                        ClipRRect(
                          borderRadius: BorderRadius.circular(tokens.xs),
                          child: Image.memory(bytes, fit: BoxFit.contain),
                        ),
                        const SizedBox(height: 12),
                      ] else if (preview?.textContent != null) ...[
                        Container(
                          padding: const EdgeInsets.all(10),
                          decoration: BoxDecoration(
                            color: c.surfaceCard,
                            borderRadius: BorderRadius.circular(tokens.xs),
                            border: Border.all(color: c.borderHairline),
                          ),
                          child: preview!.editable
                              ? Column(
                                  crossAxisAlignment:
                                      CrossAxisAlignment.stretch,
                                  children: [
                                    TextField(
                                      key: const ValueKey(
                                        'files-quick-view-editor',
                                      ),
                                      controller: _editCtrl,
                                      maxLines: 12,
                                      style: UiType.textStyle(
                                        12.5,
                                        color: c.textBody,
                                      ),
                                      decoration: const InputDecoration(
                                        isDense: true,
                                        border: InputBorder.none,
                                      ),
                                      onChanged: (_) {
                                        if (!_dirty) {
                                          setState(() => _dirty = true);
                                        }
                                      },
                                    ),
                                    if (_dirty) ...[
                                      const SizedBox(height: 8),
                                      Align(
                                        alignment: Alignment.centerRight,
                                        child: UiMixButton.preset(
                                          key: const ValueKey(
                                            'files-quick-view-save',
                                          ),
                                          label: _saving ? 'Saving…' : 'Save',
                                          style: UiMixButtonStyle.primary,
                                          compact: true,
                                          enabled: !_saving,
                                          onPressed: () async {
                                            setState(() => _saving = true);
                                            try {
                                              await widget.controller
                                                  .savePreviewText(
                                                    _editCtrl.text,
                                                  );
                                              if (mounted) {
                                                setState(() {
                                                  _saving = false;
                                                  _dirty = false;
                                                });
                                              }
                                            } catch (_) {
                                              if (mounted) {
                                                setState(() => _saving = false);
                                              }
                                            }
                                          },
                                        ),
                                      ),
                                    ],
                                  ],
                                )
                              : SelectableText(
                                  preview.textContent!,
                                  style: UiType.textStyle(
                                    12.5,
                                    color: c.textBody,
                                  ),
                                ),
                        ),
                        const SizedBox(height: 12),
                      ] else if (preview?.note != null) ...[
                        Container(
                          padding: const EdgeInsets.all(12),
                          decoration: BoxDecoration(
                            color: c.surfaceCard,
                            borderRadius: BorderRadius.circular(tokens.xs),
                            border: Border.all(color: c.borderHairline),
                          ),
                          child: Text(
                            preview!.note!,
                            style: UiType.textStyle(13, color: c.textMuted),
                          ),
                        ),
                        const SizedBox(height: 12),
                      ],
                      if (item != null) ...[
                        _MetaRow(label: 'Type', value: item.typeLabel),
                        _MetaRow(
                          label: 'Size',
                          value: formatByteSize(item.sizeBytes),
                        ),
                        if (item.displayPath != null)
                          _MetaRow(label: 'Path', value: item.displayPath!),
                        const SizedBox(height: 12),
                        Wrap(
                          spacing: 6,
                          runSpacing: 6,
                          children: [
                            if (widget.onAskIno != null)
                              UiMixButton.preset(
                                label: 'Ask Ino',
                                iconData: LucideIcons.sparkles,
                                style: UiMixButtonStyle.primary,
                                compact: true,
                                onPressed: () => widget.onAskIno!(item),
                              ),
                            if (widget.onDownload != null &&
                                item.contentUrl != null)
                              UiMixButton.preset(
                                label: 'Download',
                                iconData: LucideIcons.download,
                                style: UiMixButtonStyle.secondary,
                                compact: true,
                                onPressed: () => widget.onDownload!(item),
                              ),
                            UiMixButton.preset(
                              label: 'Copy Path',
                              style: UiMixButtonStyle.ghost,
                              compact: true,
                              onPressed: () => Clipboard.setData(
                                ClipboardData(
                                  text: item.displayPath ?? item.name,
                                ),
                              ),
                            ),
                            UiMixButton.preset(
                              label: 'Copy URI',
                              style: UiMixButtonStyle.ghost,
                              compact: true,
                              onPressed: () => Clipboard.setData(
                                ClipboardData(text: item.resolvedNeuronUri),
                              ),
                            ),
                          ],
                        ),
                      ],
                    ],
                  ),
          ),
        ],
      ),
    );
  }
}

class _MetaRow extends StatelessWidget {
  const _MetaRow({required this.label, required this.value});

  final String label;
  final String value;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 3),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          SizedBox(
            width: 56,
            child: Text(
              label,
              style: UiType.textStyle(12, color: c.textMuted),
            ),
          ),
          Expanded(
            child: Text(
              value,
              style: UiType.textStyle(12, color: c.textBody, tnum: true),
              maxLines: 2,
              overflow: TextOverflow.ellipsis,
            ),
          ),
        ],
      ),
    );
  }
}
