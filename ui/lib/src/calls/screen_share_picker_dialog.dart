import 'package:flutter/material.dart';
import 'package:flutter_webrtc/flutter_webrtc.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../theme/colors/ui_colors.dart';

/// Result selected from [ScreenSharePickerDialog].
class ScreenShareSelection {
  const ScreenShareSelection({
    required this.sourceId,
    required this.sourceName,
    required this.isWindow,
    required this.captureAudio,
    required this.mediaMode,
  });

  final String sourceId;
  final String sourceName;
  final bool isWindow;
  final bool captureAudio;
  final bool mediaMode;
}

/// Native desktop picker for sharing an entire screen or a specific window,
/// with system audio and 60fps Film / Media mode toggles.
class ScreenSharePickerDialog extends StatefulWidget {
  const ScreenSharePickerDialog({super.key});

  static Future<ScreenShareSelection?> show(BuildContext context) {
    return showDialog<ScreenShareSelection>(
      context: context,
      builder: (_) => const ScreenSharePickerDialog(),
    );
  }

  @override
  State<ScreenSharePickerDialog> createState() =>
      _ScreenSharePickerDialogState();
}

class _ScreenSharePickerDialogState extends State<ScreenSharePickerDialog> {
  List<DesktopCapturerSource> _screens = const [];
  List<DesktopCapturerSource> _windows = const [];
  bool _loading = true;
  String? _error;
  int _tab = 0; // 0 = Screens, 1 = Windows
  bool _captureAudio = true;
  bool _mediaMode = false;
  DesktopCapturerSource? _selected;

  @override
  void initState() {
    super.initState();
    _loadSources();
  }

  Future<void> _loadSources() async {
    setState(() {
      _loading = true;
      _error = null;
    });
    try {
      final sources = await desktopCapturer.getSources(
        types: [SourceType.Screen, SourceType.Window],
        thumbnailSize: ThumbnailSize(320, 180),
      );
      if (!mounted) return;
      final screens =
          sources.where((s) => s.type == SourceType.Screen).toList();
      final windows =
          sources.where((s) => s.type == SourceType.Window).toList();
      setState(() {
        _screens = screens;
        _windows = windows;
        _selected = screens.isNotEmpty
            ? screens.first
            : (windows.isNotEmpty ? windows.first : null);
        _loading = false;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _error = 'Could not enumerate screens/windows: $e';
        _loading = false;
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final items = _tab == 0 ? _screens : _windows;

    return Dialog(
      backgroundColor: c.surface,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(16),
        side: BorderSide(color: c.hairline),
      ),
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 720, maxHeight: 560),
        child: Padding(
          padding: const EdgeInsets.all(20),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Row(
                children: [
                  Icon(LucideIcons.monitorUp, color: c.accent, size: 20),
                  const SizedBox(width: 10),
                  Text(
                    'Share Screen or Window',
                    style: TextStyle(
                      color: c.strong,
                      fontSize: 16,
                      fontWeight: FontWeight.w600,
                    ),
                  ),
                  const Spacer(),
                  IconButton(
                    tooltip: 'Refresh sources',
                    icon: Icon(LucideIcons.refreshCw,
                        size: 16, color: c.muted),
                    onPressed: _loadSources,
                  ),
                  IconButton(
                    tooltip: 'Close',
                    icon: Icon(LucideIcons.x, size: 18, color: c.muted),
                    onPressed: () => Navigator.of(context).pop(),
                  ),
                ],
              ),
              const SizedBox(height: 12),
              Row(
                children: [
                  _TabChip(
                    label: 'Screens (${_screens.length})',
                    icon: LucideIcons.monitor,
                    selected: _tab == 0,
                    onTap: () => setState(() => _tab = 0),
                  ),
                  const SizedBox(width: 8),
                  _TabChip(
                    label: 'Windows (${_windows.length})',
                    icon: LucideIcons.appWindow,
                    selected: _tab == 1,
                    onTap: () => setState(() => _tab = 1),
                  ),
                ],
              ),
              const SizedBox(height: 12),
              Expanded(
                child: _loading
                    ? const Center(child: CircularProgressIndicator())
                    : _error != null
                        ? Center(
                            child: Text(
                              _error!,
                              style: TextStyle(color: c.error, fontSize: 13),
                            ),
                          )
                        : items.isEmpty
                            ? Center(
                                child: Text(
                                  _tab == 0
                                      ? 'No screens detected.'
                                      : 'No shareable windows detected.',
                                  style: TextStyle(color: c.muted),
                                ),
                              )
                            : GridView.builder(
                                gridDelegate:
                                    const SliverGridDelegateWithFixedCrossAxisCount(
                                  crossAxisCount: 3,
                                  mainAxisSpacing: 10,
                                  crossAxisSpacing: 10,
                                  childAspectRatio: 1.35,
                                ),
                                itemCount: items.length,
                                itemBuilder: (context, index) {
                                  final src = items[index];
                                  final isSel = _selected?.id == src.id;
                                  final thumb = src.thumbnail;
                                  return InkWell(
                                    borderRadius: BorderRadius.circular(10),
                                    onTap: () =>
                                        setState(() => _selected = src),
                                    onDoubleTap: () => _confirm(src),
                                    child: Container(
                                      decoration: BoxDecoration(
                                        color: c.elevated,
                                        borderRadius: BorderRadius.circular(10),
                                        border: Border.all(
                                          color: isSel ? c.accent : c.hairline,
                                          width: isSel ? 2 : 1,
                                        ),
                                      ),
                                      padding: const EdgeInsets.all(6),
                                      child: Column(
                                        crossAxisAlignment:
                                            CrossAxisAlignment.stretch,
                                        children: [
                                          Expanded(
                                            child: ClipRRect(
                                              borderRadius:
                                                  BorderRadius.circular(6),
                                              child: thumb != null &&
                                                      thumb.isNotEmpty
                                                  ? Image.memory(
                                                      thumb,
                                                      fit: BoxFit.cover,
                                                    )
                                                  : Container(
                                                      color: c.page,
                                                      child: Icon(
                                                        _tab == 0
                                                            ? LucideIcons.monitor
                                                            : LucideIcons
                                                                .appWindow,
                                                        color: c.muted,
                                                      ),
                                                    ),
                                            ),
                                          ),
                                          const SizedBox(height: 6),
                                          Text(
                                            src.name,
                                            maxLines: 1,
                                            overflow: TextOverflow.ellipsis,
                                            style: TextStyle(
                                              color: c.strong,
                                              fontSize: 12,
                                              fontWeight: isSel
                                                  ? FontWeight.w600
                                                  : FontWeight.w400,
                                            ),
                                          ),
                                        ],
                                      ),
                                    ),
                                  );
                                },
                              ),
              ),
              const SizedBox(height: 12),
              Divider(color: c.hairline, height: 1),
              const SizedBox(height: 12),
              Row(
                children: [
                  Expanded(
                    child: Wrap(
                      spacing: 16,
                      runSpacing: 8,
                      children: [
                        _TogglePill(
                          icon: LucideIcons.volume2,
                          label: 'Share system audio',
                          value: _captureAudio,
                          onChanged: (v) => setState(() => _captureAudio = v),
                        ),
                        _TogglePill(
                          icon: LucideIcons.film,
                          label: 'Film / Media mode (60 fps)',
                          value: _mediaMode,
                          onChanged: (v) => setState(() {
                            _mediaMode = v;
                            if (v) _captureAudio = true;
                          }),
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(width: 12),
                  TextButton(
                    onPressed: () => Navigator.of(context).pop(),
                    child: const Text('Cancel'),
                  ),
                  const SizedBox(width: 8),
                  FilledButton.icon(
                    onPressed:
                        _selected == null ? null : () => _confirm(_selected!),
                    icon: const Icon(LucideIcons.monitorUp, size: 16),
                    label: const Text('Share'),
                  ),
                ],
              ),
            ],
          ),
        ),
      ),
    );
  }

  void _confirm(DesktopCapturerSource src) {
    Navigator.of(context).pop(
      ScreenShareSelection(
        sourceId: src.id,
        sourceName: src.name,
        isWindow: src.type == SourceType.Window,
        captureAudio: _captureAudio,
        mediaMode: _mediaMode,
      ),
    );
  }
}

class _TabChip extends StatelessWidget {
  const _TabChip({
    required this.label,
    required this.icon,
    required this.selected,
    required this.onTap,
  });

  final String label;
  final IconData icon;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return InkWell(
      borderRadius: BorderRadius.circular(8),
      onTap: onTap,
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 7),
        decoration: BoxDecoration(
          color: selected ? c.accent.withValues(alpha: 0.16) : c.elevated,
          borderRadius: BorderRadius.circular(8),
          border: Border.all(color: selected ? c.accent : c.hairline),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(icon, size: 14, color: selected ? c.accent : c.muted),
            const SizedBox(width: 6),
            Text(
              label,
              style: TextStyle(
                color: selected ? c.accent : c.strong,
                fontSize: 12.5,
                fontWeight: FontWeight.w600,
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _TogglePill extends StatelessWidget {
  const _TogglePill({
    required this.icon,
    required this.label,
    required this.value,
    required this.onChanged,
  });

  final IconData icon;
  final String label;
  final bool value;
  final ValueChanged<bool> onChanged;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return InkWell(
      borderRadius: BorderRadius.circular(8),
      onTap: () => onChanged(!value),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Checkbox(
            value: value,
            onChanged: (v) => onChanged(v ?? false),
            visualDensity: VisualDensity.compact,
          ),
          Icon(icon, size: 14, color: value ? c.accent : c.muted),
          const SizedBox(width: 6),
          Text(
            label,
            style: TextStyle(
              color: c.strong,
              fontSize: 12.5,
              fontWeight: FontWeight.w500,
            ),
          ),
        ],
      ),
    );
  }
}
