import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_webrtc/flutter_webrtc.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';

final class ScreenShareSelection {
  const ScreenShareSelection({
    required this.sourceId,
    required this.sourceName,
    required this.captureAudio,
  });

  final String sourceId;
  final String sourceName;
  final bool captureAudio;
}

class ScreenSharePickerDialog extends StatefulWidget {
  const ScreenSharePickerDialog({super.key});

  static Future<ScreenShareSelection?> show(BuildContext context) =>
      showDialog<ScreenShareSelection>(
        context: context,
        builder: (_) => const ScreenSharePickerDialog(),
      );

  @override
  State<ScreenSharePickerDialog> createState() =>
      _ScreenSharePickerDialogState();
}

class _ScreenSharePickerDialogState extends State<ScreenSharePickerDialog> {
  List<DesktopCapturerSource> _sources = const [];
  DesktopCapturerSource? _selected;
  bool _captureAudio = true;
  bool _loading = true;
  String? _error;

  @override
  void initState() {
    super.initState();
    unawaited(_load());
  }

  Future<void> _load() async {
    try {
      final list = await desktopCapturer.getSources(
        types: [SourceType.Screen, SourceType.Window],
        thumbnailSize: ThumbnailSize(240, 135),
      );
      if (!mounted) return;
      setState(() {
        _sources = list;
        _selected = list.isNotEmpty ? list.first : null;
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
    return AlertDialog(
      backgroundColor: c.surface,
      title: Text(
        'Share Screen or Window',
        style: UiType.textStyle(16, weight: FontWeight.w600, color: c.strong),
      ),
      content: SizedBox(
        width: 520,
        height: 320,
        child: _loading
            ? const Center(child: CircularProgressIndicator())
            : _error != null
                ? Center(child: Text(_error!, style: UiType.textStyle(13, color: c.error)))
                : GridView.builder(
                    gridDelegate: const SliverGridDelegateWithFixedCrossAxisCount(
                      crossAxisCount: 2,
                      crossAxisSpacing: 10,
                      mainAxisSpacing: 10,
                      childAspectRatio: 16 / 11,
                    ),
                    itemCount: _sources.length,
                    itemBuilder: (_, i) {
                      final s = _sources[i];
                      final picked = s.id == _selected?.id;
                      return InkWell(
                        onTap: () => setState(() => _selected = s),
                        borderRadius: BorderRadius.circular(10),
                        child: Container(
                          padding: const EdgeInsets.all(8),
                          decoration: BoxDecoration(
                            color: c.surfaceCard,
                            borderRadius: BorderRadius.circular(10),
                            border: Border.all(
                              color: picked ? c.accent : c.borderHairline,
                              width: picked ? 2 : 1,
                            ),
                          ),
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.stretch,
                            children: [
                              Expanded(
                                child: s.thumbnail != null
                                    ? ClipRRect(
                                        borderRadius: BorderRadius.circular(6),
                                        child: Image.memory(s.thumbnail!, fit: BoxFit.cover),
                                      )
                                    : Icon(LucideIcons.monitor, color: c.textMuted),
                              ),
                              const SizedBox(height: 6),
                              Text(
                                s.name,
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                                style: UiType.textStyle(12, color: c.textBody),
                              ),
                            ],
                          ),
                        ),
                      );
                    },
                  ),
      ),
      actions: [
        Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Checkbox(
              value: _captureAudio,
              onChanged: (v) => setState(() => _captureAudio = v ?? true),
            ),
            Text('Share audio', style: UiType.textStyle(12, color: c.textBody)),
          ],
        ),
        TextButton(
          onPressed: () => Navigator.of(context).pop(),
          child: const Text('Cancel'),
        ),
        FilledButton(
          onPressed: _selected == null
              ? null
              : () => Navigator.of(context).pop(
                    ScreenShareSelection(
                      sourceId: _selected!.id,
                      sourceName: _selected!.name,
                      captureAudio: _captureAudio,
                    ),
                  ),
          child: const Text('Share'),
        ),
      ],
    );
  }
}
