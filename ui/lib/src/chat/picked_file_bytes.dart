import 'dart:convert';
import 'dart:typed_data';

import 'package:file_picker/file_picker.dart';
import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../core/host_environment.dart';
import '../theme/colors/ui_colors.dart';
import '../theme/tokens/ui_tokens.dart';
import '../theme/tokens/ui_type.dart';
import 'picked_file_bytes_io.dart'
    if (dart.library.js_interop) 'picked_file_bytes_web.dart'
    as file_bytes;

export 'package:file_picker/file_picker.dart'
    show FilePickerResult, FileType, PlatformFile;

typedef SovereignWorkspaceFilesLoader = Future<List<PlatformFile>> Function();

/// Unified OS-aware file picker facade (#931):
/// - On Web, Windows, macOS, and standard GTK Linux desktop clients, delegates
///   transparently to `FilePicker.platform.pickFiles(...)`.
/// - On bare-metal Sovereign OS (`IntoChatOSHostEnv.isSovereignBareMetal`), opens
///   [SovereignWorkspaceFilePickerModal] inside the Flutter shell so zero
///   `zenity` / `kdialog` / `xdg-desktop-portal` subprocesses ever spawn.
abstract final class OsFilePicker {
  @visibleForTesting
  static bool? debugForceSovereignMode;

  @visibleForTesting
  static SovereignWorkspaceFilesLoader? debugWorkspaceFilesLoader;

  static bool get _useSovereignInternalModal =>
      debugForceSovereignMode ?? IntoChatOSHostEnv.isSovereignBareMetal();

  static Future<FilePickerResult?> pickFiles(
    BuildContext context, {
    FileType type = FileType.any,
    bool allowMultiple = false,
    bool withData = true,
  }) async {
    if (!_useSovereignInternalModal) {
      return FilePicker.platform.pickFiles(
        type: type,
        allowMultiple: allowMultiple,
        withData: withData,
      );
    }
    if (!context.mounted) return null;
    final selected = await showDialog<List<PlatformFile>>(
      context: context,
      builder: (dialogCtx) => SovereignWorkspaceFilePickerModal(
        allowMultiple: allowMultiple,
        imagesOnly: type == FileType.image,
        loader: debugWorkspaceFilesLoader,
      ),
    );
    if (selected == null || selected.isEmpty) return null;
    return FilePickerResult(selected);
  }
}

/// Resolves bytes for a [PlatformFile], falling back to streaming from [PlatformFile.path]
/// on desktop/mobile when `FilePicker` omits in-memory bytes for large files.
Future<Uint8List?> resolvePickedFileBytes(PlatformFile picked) async {
  if (picked.bytes != null) return picked.bytes;
  return file_bytes.readLocalFileBytes(picked.path);
}

/// In-shell Sovereign Workspace & Confined USB media file selector (#931).
class SovereignWorkspaceFilePickerModal extends StatefulWidget {
  const SovereignWorkspaceFilePickerModal({
    super.key,
    this.allowMultiple = false,
    this.imagesOnly = false,
    this.loader,
  });

  final bool allowMultiple;
  final bool imagesOnly;
  final SovereignWorkspaceFilesLoader? loader;

  @override
  State<SovereignWorkspaceFilePickerModal> createState() =>
      _SovereignWorkspaceFilePickerModalState();
}

class _SovereignWorkspaceFilePickerModalState
    extends State<SovereignWorkspaceFilePickerModal> {
  final TextEditingController _nameCtrl = TextEditingController(
    text: 'note.txt',
  );
  final TextEditingController _contentCtrl = TextEditingController();
  List<PlatformFile> _entries = const [];
  final Set<int> _selectedIndices = {};
  bool _loading = true;
  bool _composeInline = false;

  @override
  void initState() {
    super.initState();
    _loadEntries();
  }

  @override
  void dispose() {
    _nameCtrl.dispose();
    _contentCtrl.dispose();
    super.dispose();
  }

  Future<void> _loadEntries() async {
    try {
      final loaded = widget.loader != null
          ? await widget.loader!()
          : const <PlatformFile>[];
      final filtered = widget.imagesOnly
          ? loaded.where((f) => _looksLikeImage(f.name)).toList()
          : loaded;
      if (!mounted) return;
      setState(() {
        _entries = filtered;
        _loading = false;
      });
    } catch (_) {
      if (mounted) setState(() => _loading = false);
    }
  }

  static const List<List<int>> _imageSuffixAscii = [
    [0x2e, 0x70, 0x6e, 0x67], // .png
    [0x2e, 0x6a, 0x70, 0x67], // .jpg
    [0x2e, 0x6a, 0x70, 0x65, 0x67], // .jpeg
    [0x2e, 0x77, 0x65, 0x62, 0x70], // .webp
    [0x2e, 0x67, 0x69, 0x66], // .gif
  ];

  static bool _looksLikeImage(String name) {
    final units = name.codeUnits;
    for (final suffix in _imageSuffixAscii) {
      if (units.length < suffix.length) continue;
      final offset = units.length - suffix.length;
      var match = true;
      for (var i = 0; i < suffix.length; i++) {
        final unit = units[offset + i];
        final folded = (unit >= 0x41 && unit <= 0x5a) ? (unit + 0x20) : unit;
        if (folded != suffix[i]) {
          match = false;
          break;
        }
      }
      if (match) return true;
    }
    return false;
  }

  void _confirmSelection() {
    if (_composeInline) {
      final rawName = _nameCtrl.text.trim();
      if (rawName.isEmpty) return;
      final bytes = Uint8List.fromList(utf8.encode(_contentCtrl.text));
      Navigator.of(context)
          .pop([PlatformFile(name: rawName, size: bytes.length, bytes: bytes)]);
      return;
    }
    if (_selectedIndices.isEmpty) return;
    final picked = [for (final idx in _selectedIndices) _entries[idx]];
    Navigator.of(context).pop(picked);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Dialog(
      key: const ValueKey('sovereign-workspace-file-picker'),
      backgroundColor: c.surfaceElevated,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(tokens.window),
        side: BorderSide(color: c.borderHairline),
      ),
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 480, maxHeight: 440),
        child: Padding(
          padding: const EdgeInsets.all(16),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Row(
                children: [
                  Icon(LucideIcons.folderLock, size: 18, color: c.accent),
                  const SizedBox(width: 8),
                  Expanded(
                    child: Text(
                      widget.imagesOnly
                          ? 'Select Workspace Image'
                          : 'Sovereign Workspace Storage',
                      style: UiType.textStyle(
                        14,
                        weight: FontWeight.w700,
                        color: c.textStrong,
                      ),
                    ),
                  ),
                  TextButton(
                    key: const ValueKey('sovereign-picker-toggle-inline'),
                    onPressed: () =>
                        setState(() => _composeInline = !_composeInline),
                    child: Text(
                      _composeInline ? 'Browse files' : 'New snippet',
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 12),
              Expanded(
                child: _composeInline
                    ? Column(
                        children: [
                          TextField(
                            key: const ValueKey('sovereign-picker-name-field'),
                            controller: _nameCtrl,
                            decoration: const InputDecoration(
                              labelText: 'File name',
                              isDense: true,
                            ),
                          ),
                          const SizedBox(height: 8),
                          Expanded(
                            child: TextField(
                              key: const ValueKey(
                                'sovereign-picker-content-field',
                              ),
                              controller: _contentCtrl,
                              maxLines: null,
                              expands: true,
                              decoration: const InputDecoration(
                                labelText: 'Contents',
                                alignLabelWithHint: true,
                              ),
                            ),
                          ),
                        ],
                      )
                    : _loading
                    ? const Center(child: CircularProgressIndicator())
                    : _entries.isEmpty
                    ? Center(
                        child: Text(
                          'No files in confined workspace storage or mounted USB media.',
                          textAlign: TextAlign.center,
                          style: UiType.textStyle(12.5, color: c.textMuted),
                        ),
                      )
                    : ListView.builder(
                        itemCount: _entries.length,
                        itemBuilder: (_, idx) {
                          final item = _entries[idx];
                          final selected = _selectedIndices.contains(idx);
                          return ListTile(
                            key: ValueKey('sovereign-picker-item-${item.name}'),
                            dense: true,
                            selected: selected,
                            leading: Icon(
                              LucideIcons.file,
                              size: 16,
                              color: selected ? c.accent : c.textMuted,
                            ),
                            title: Text(
                              item.name,
                              style: UiType.textStyle(
                                13,
                                weight: selected
                                    ? FontWeight.w700
                                    : FontWeight.w500,
                                color: c.textStrong,
                              ),
                            ),
                            trailing: Text(
                              '${item.size} B',
                              style: UiType.textStyle(11.5, color: c.textMuted),
                            ),
                            onTap: () {
                              setState(() {
                                if (widget.allowMultiple) {
                                  if (selected) {
                                    _selectedIndices.remove(idx);
                                  } else {
                                    _selectedIndices.add(idx);
                                  }
                                } else {
                                  _selectedIndices
                                    ..clear()
                                    ..add(idx);
                                }
                              });
                            },
                          );
                        },
                      ),
              ),
              const SizedBox(height: 12),
              Row(
                mainAxisAlignment: MainAxisAlignment.end,
                children: [
                  TextButton(
                    key: const ValueKey('sovereign-picker-cancel'),
                    onPressed: () => Navigator.of(context).pop(),
                    child: const Text('Cancel'),
                  ),
                  const SizedBox(width: 8),
                  FilledButton(
                    key: const ValueKey('sovereign-picker-confirm'),
                    onPressed: (_composeInline || _selectedIndices.isNotEmpty)
                        ? _confirmSelection
                        : null,
                    child: const Text('Attach'),
                  ),
                ],
              ),
            ],
          ),
        ),
      ),
    );
  }
}
