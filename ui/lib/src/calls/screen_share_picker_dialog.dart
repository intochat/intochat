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
part 'screen_share_picker_dialog_body.dart';
part 'screen_share_picker_dialog_widgets.dart';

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
  int _tab = 0;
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

  void _rebuild(VoidCallback fn) => setState(fn);

  @override
  Widget build(BuildContext context) => _buildDialog(context);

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

