import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_webrtc/flutter_webrtc.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../core/friendly_error_formatter.dart';
import '../primitives/primitives.dart';
import '../theme/colors/ui_colors.dart';
import '../theme/mix/ui_theme.dart';
import '../theme/tokens/ui_shadows.dart';
import '../theme/tokens/ui_tokens.dart';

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
/// with system audio and 60fps Film / Media mode toggles (`DESIGN.md` §13.5).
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
    unawaited(_loadSources());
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
      final screens = sources
          .where((s) => s.type == SourceType.Screen)
          .toList();
      final windows = sources
          .where((s) => s.type == SourceType.Window)
          .toList();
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
        _error = '$e';
        _loading = false;
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final items = _tab == 0 ? _screens : _windows;

    return Dialog(
      backgroundColor: UiColors.transparent,
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 720, maxHeight: 580),
        child: Container(
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(tokens.panel),
            border: Border.all(color: c.borderHairline),
            boxShadow: UiShadows.xl(c),
          ),
          padding: const EdgeInsets.all(20),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Row(
                children: [
                  Container(
                    width: 34,
                    height: 34,
                    decoration: BoxDecoration(
                      color: c.accentTint,
                      borderRadius: BorderRadius.circular(tokens.sm),
                    ),
                    child: Icon(
                      LucideIcons.monitorUp,
                      color: c.accent,
                      size: 18,
                    ),
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: Text(
                      'Share screen or window',
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.displayStyle(
                        20,
                        color: c.textStrong,
                        weight: FontWeight.w700,
                      ),
                    ),
                  ),
                  UiMixIconButton(
                    icon: LucideIcons.refreshCw,
                    tooltip: 'Refresh sources',
                    size: 28,
                    iconSize: 15,
                    onPressed: _loadSources,
                  ),
                  const SizedBox(width: 4),
                  UiMixIconButton(
                    icon: LucideIcons.x,
                    tooltip: 'Close',
                    size: 28,
                    iconSize: 16,
                    onPressed: () => Navigator.of(context).pop(),
                  ),
                ],
              ),
              const SizedBox(height: 14),
              Wrap(
                spacing: 8,
                runSpacing: 8,
                children: [
                  _TabChip(
                    label: 'Screens (${_screens.length})',
                    icon: LucideIcons.monitor,
                    selected: _tab == 0,
                    onTap: () => setState(() => _tab = 0),
                  ),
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
                    ? Center(
                        child: Column(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            UiLottie(
                              asset: 'assets/lottie/loading_orbit.json',
                              width: 40,
                              height: 40,
                              fallbackIcon: 'monitor',
                              fallbackColor: c.accent,
                            ),
                            const SizedBox(height: 8),
                            Text(
                              'Looking for screens and windows…',
                              style: UiType.textStyle(13, color: c.textMuted),
                            ),
                          ],
                        ),
                      )
                    : _error != null
                    ? Center(
                        child: UiErrorBoundaryCard(
                          title: 'Could not list screens or windows',
                          message: FriendlyErrorFormatter.format(
                            _error!,
                            action: 'list screens and windows',
                          ).summary,
                          detail: _error,
                          onRetry: _loadSources,
                        ),
                      )
                    : items.isEmpty
                    ? Center(
                        child: Text(
                          _tab == 0
                              ? 'No screens detected.'
                              : 'No shareable windows detected.',
                          style: UiType.textStyle(13.5, color: c.textMuted),
                        ),
                      )
                    : LayoutBuilder(
                        builder: (context, constraints) {
                          final cols = constraints.maxWidth < 480 ? 2 : 3;
                          return GridView.builder(
                            gridDelegate:
                                SliverGridDelegateWithFixedCrossAxisCount(
                                  crossAxisCount: cols,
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
                                borderRadius: BorderRadius.circular(
                                  tokens.button,
                                ),
                                onTap: () => setState(() => _selected = src),
                                onDoubleTap: () => _confirm(src),
                                child: Container(
                                  decoration: BoxDecoration(
                                    color: isSel ? c.accentTint : c.surfaceSunk,
                                    borderRadius: BorderRadius.circular(
                                      tokens.button,
                                    ),
                                    border: Border.all(
                                      color: isSel
                                          ? c.accent
                                          : c.borderHairline,
                                      width: isSel ? 1.5 : 1,
                                    ),
                                  ),
                                  padding: const EdgeInsets.all(6),
                                  child: Column(
                                    crossAxisAlignment:
                                        CrossAxisAlignment.stretch,
                                    children: [
                                      Expanded(
                                        child: ClipRRect(
                                          borderRadius: BorderRadius.circular(
                                            tokens.xs,
                                          ),
                                          child:
                                              thumb != null && thumb.isNotEmpty
                                              ? Image.memory(
                                                  thumb,
                                                  fit: BoxFit.cover,
                                                )
                                              : Container(
                                                  color: c.surfacePage,
                                                  child: Icon(
                                                    _tab == 0
                                                        ? LucideIcons.monitor
                                                        : LucideIcons.appWindow,
                                                    color: c.textMuted,
                                                  ),
                                                ),
                                        ),
                                      ),
                                      const SizedBox(height: 6),
                                      Text(
                                        src.name,
                                        maxLines: 1,
                                        overflow: TextOverflow.ellipsis,
                                        style: UiType.textStyle(
                                          12,
                                          color: c.textStrong,
                                          weight: isSel
                                              ? FontWeight.w600
                                              : FontWeight.w500,
                                        ),
                                      ),
                                    ],
                                  ),
                                ),
                              );
                            },
                          );
                        },
                      ),
              ),
              const SizedBox(height: 12),
              Container(height: 1, color: c.borderHairline),
              const SizedBox(height: 12),
              Wrap(
                spacing: 12,
                runSpacing: 10,
                alignment: WrapAlignment.spaceBetween,
                crossAxisAlignment: WrapCrossAlignment.center,
                children: [
                  Wrap(
                    spacing: 14,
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
                  Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      UiMixButton.preset(
                        label: 'Cancel',
                        style: UiMixButtonStyle.secondary,
                        onPressed: () => Navigator.of(context).pop(),
                      ),
                      const SizedBox(width: 8),
                      UiMixButton.preset(
                        label: 'Share',
                        iconData: LucideIcons.monitorUp,
                        style: UiMixButtonStyle.primary,
                        onPressed: _selected == null
                            ? null
                            : () => _confirm(_selected!),
                      ),
                    ],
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
      borderRadius: BorderRadius.circular(UiRadius.sm),
      onTap: onTap,
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 7),
        decoration: BoxDecoration(
          color: selected ? c.accentTint : c.surfaceSunk,
          borderRadius: BorderRadius.circular(UiRadius.sm),
          border: Border.all(color: selected ? c.accent : c.borderHairline),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(icon, size: 14, color: selected ? c.accent : c.textMuted),
            const SizedBox(width: 6),
            Text(
              label,
              style: UiType.tabularStyle(
                12.5,
                color: selected ? c.accent : c.textStrong,
                weight: FontWeight.w600,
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
      borderRadius: BorderRadius.circular(UiRadius.sm),
      onTap: () => onChanged(!value),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          UiMixCheckbox(value: value, onChanged: onChanged),
          const SizedBox(width: 6),
          Icon(icon, size: 14, color: value ? c.accent : c.textMuted),
          const SizedBox(width: 6),
          Text(
            label,
            style: UiType.textStyle(
              12.5,
              color: c.textStrong,
              weight: FontWeight.w500,
            ),
          ),
        ],
      ),
    );
  }
}
