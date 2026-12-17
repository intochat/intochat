import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:gpt_markdown/gpt_markdown.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_shadows.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'files_browser_client.dart';
import 'files_workspace_controller.dart';

/// Collapsible QuickView right inspector pane (`DESIGN.md §15.2`):
/// - `48px` header with filename + meta + close button
/// - Body on `surfaceSunk` with Markdown / [UiCodeFeatureBlock] / image / document preview
/// - Optional Edit / Preview switch for editable text files + inline Save
/// - Compact metadata rows + overflow-safe `Ask Ino`, `Download`, `Copy Path`, `Copy URI`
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

enum _QuickViewTextMode { edit, preview }

class _FilesQuickViewPaneState extends State<FilesQuickViewPane> {
  final _editCtrl = TextEditingController();
  String? _loadedItemId;
  bool _dirty = false;
  bool _saving = false;
  _QuickViewTextMode _textMode = _QuickViewTextMode.edit;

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
      _textMode = preview.editable
          ? _QuickViewTextMode.edit
          : _QuickViewTextMode.preview;
    }
  }

  String _codeLanguageFor(String name) {
    final ext = name.contains('.') ? name.split('.').last.toLowerCase() : '';
    return switch (ext) {
      'feature' => 'gherkin',
      'cs' || 'csx' => 'csharp',
      'dart' => 'dart',
      'json' => 'json',
      'ts' || 'tsx' => 'typescript',
      'js' || 'jsx' => 'javascript',
      'py' => 'python',
      'yaml' || 'yml' => 'yaml',
      'sh' || 'bash' || 'ps1' => 'shell',
      'sql' => 'sql',
      'xml' || 'html' || 'svg' => 'xml',
      _ => 'text',
    };
  }

  bool _isMarkdown(String name) {
    final lower = name.toLowerCase();
    return lower.endsWith('.md') || lower.endsWith('.markdown');
  }

  bool _isCodeFile(String name) {
    final ext = name.contains('.') ? name.split('.').last.toLowerCase() : '';
    return const {
      'feature',
      'cs',
      'csx',
      'dart',
      'json',
      'ts',
      'tsx',
      'js',
      'jsx',
      'py',
      'yaml',
      'yml',
      'sh',
      'bash',
      'ps1',
      'sql',
      'xml',
      'html',
      'css',
    }.contains(ext);
  }

  Widget _buildReadOnlyTextSurface(
    UiColors c,
    UiTokens tokens,
    String fileName,
    String text,
  ) {
    if (_isMarkdown(fileName)) {
      return Container(
        padding: const EdgeInsets.all(16),
        decoration: BoxDecoration(
          color: c.surfaceCard,
          borderRadius: BorderRadius.circular(tokens.card),
          border: Border.all(color: c.borderHairline),
          boxShadow: UiShadows.md(c),
        ),
        child: GptMarkdown(
          text,
          style: UiType.textStyle(13.5, color: c.textBody, height: 1.55),
        ),
      );
    }
    if (_isCodeFile(fileName)) {
      return UiCodeFeatureBlock(
        title: fileName,
        language: _codeLanguageFor(fileName),
        code: text,
        maxHeight: 340,
      );
    }
    return Container(
      padding: const EdgeInsets.all(14),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(tokens.card),
        border: Border.all(color: c.borderHairline),
        boxShadow: UiShadows.md(c),
      ),
      child: SelectableText(
        text,
        style: UiType.textStyle(13, color: c.textBody, height: 1.5),
      ),
    );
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
                        if (preview!.editable) ...[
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
                        ],
                        if (preview.editable &&
                            _textMode == _QuickViewTextMode.edit)
                          Container(
                            padding: const EdgeInsets.all(12),
                            decoration: BoxDecoration(
                              color: c.surfaceCard,
                              borderRadius: BorderRadius.circular(tokens.card),
                              border: Border.all(color: c.borderHairline),
                            ),
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.stretch,
                              children: [
                                TextField(
                                  key: const ValueKey(
                                    'files-quick-view-editor',
                                  ),
                                  controller: _editCtrl,
                                  maxLines: 12,
                                  style: _isCodeFile(title)
                                      ? UiType.codeStyle(
                                          12.5,
                                          color: c.textBody,
                                        )
                                      : UiType.textStyle(
                                          13,
                                          color: c.textBody,
                                          height: 1.5,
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
                                      allowEllipsis: false,
                                      enabled: !_saving,
                                      onPressed: () async {
                                        setState(() => _saving = true);
                                        try {
                                          await widget.controller
                                              .savePreviewText(_editCtrl.text);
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
                            ),
                          )
                        else
                          _buildReadOnlyTextSurface(
                            c,
                            tokens,
                            title,
                            preview.editable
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
                      if (item != null) ...[
                        Container(
                          padding: const EdgeInsets.all(12),
                          decoration: BoxDecoration(
                            color: c.surfaceCard,
                            borderRadius: BorderRadius.circular(tokens.card),
                            border: Border.all(color: c.borderHairline),
                          ),
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.stretch,
                            children: [
                              _MetaRow(label: 'Type', value: item.typeLabel),
                              _MetaRow(
                                label: 'Size',
                                value: formatByteSize(item.sizeBytes),
                              ),
                              if (item.displayPath != null)
                                _MetaRow(
                                  label: 'Path',
                                  value: item.displayPath!,
                                ),
                            ],
                          ),
                        ),
                        const SizedBox(height: 12),
                        UiOverflowSafeActionRow(
                          maxVisible: 2,
                          actions: [
                            if (widget.onAskIno != null)
                              UiMixButton.preset(
                                label: 'Ask Ino',
                                iconData: LucideIcons.sparkles,
                                style: UiMixButtonStyle.primary,
                                compact: true,
                                allowEllipsis: false,
                                onPressed: () => widget.onAskIno!(item),
                              ),
                            if (widget.onDownload != null &&
                                item.contentUrl != null)
                              UiMixButton.preset(
                                label: 'Download',
                                iconData: LucideIcons.download,
                                style: UiMixButtonStyle.secondary,
                                compact: true,
                                allowEllipsis: false,
                                onPressed: () => widget.onDownload!(item),
                              ),
                            UiMixButton.preset(
                              label: 'Copy Path',
                              iconData: LucideIcons.link,
                              style: UiMixButtonStyle.secondary,
                              compact: true,
                              allowEllipsis: false,
                              onPressed: () => Clipboard.setData(
                                ClipboardData(
                                  text: item.displayPath ?? item.name,
                                ),
                              ),
                            ),
                            UiMixButton.preset(
                              label: 'Copy URI',
                              iconData: LucideIcons.cpu,
                              style: UiMixButtonStyle.secondary,
                              compact: true,
                              allowEllipsis: false,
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
            child: Text(label, style: UiType.textStyle(12, color: c.textMuted)),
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
