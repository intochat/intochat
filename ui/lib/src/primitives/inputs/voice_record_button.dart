import 'dart:async';
import 'dart:typed_data';

import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../media/voice_recorder.dart';
import '../../theme/colors/ui_colors.dart';

class UiVoiceInput extends StatefulWidget {
  const UiVoiceInput({
    super.key,
    this.onTranscribe,
    this.onDraft,
    this.onAudio,
    this.enabled = true,
    this.label,
    this.onBegin,
    this.onCancel,
    this.onCaptureError,
    this.holdToRecord = false,
  });

  final bool holdToRecord;
  final Future<String> Function(Uint8List audio, String fileName)? onTranscribe;
  final ValueChanged<String>? onDraft;
  final Future<void> Function(Uint8List audio, String mimeType)? onAudio;
  final bool enabled;
  final String? label;
  final Future<void> Function()? onBegin;
  final Future<void> Function()? onCancel;
  final Future<void> Function(String)? onCaptureError;

  @override
  State<UiVoiceInput> createState() => _UiVoiceInputState();
}

class _UiVoiceInputState extends State<UiVoiceInput>
    with WidgetsBindingObserver {
  final VoiceRecorder _recorder = VoiceRecorder();
  bool _submitting = false;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state != AppLifecycleState.resumed && _recorder.isRecording) {
      unawaited(_cancel());
    }
  }

  @override
  void didUpdateWidget(covariant UiVoiceInput oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.enabled && !widget.enabled && _recorder.isRecording) {
      unawaited(_cancel());
    }
  }

  Future<void> _cancel() async {
    await _recorder.cancel();
    await widget.onCancel?.call();
  }

  Future<void> _toggle() async {
    if (_submitting) return;
    if (!_recorder.isRecording) {
      await widget.onBegin?.call();
      await _recorder.start();
      if (_recorder.lastError != null) {
        await widget.onCaptureError?.call(_recorder.lastError!);
      }
      return;
    }
    setState(() => _submitting = true);
    try {
      final clip = await _recorder.stop();
      if (clip == null) {
        if (_recorder.lastError != null) {
          await widget.onCaptureError?.call(_recorder.lastError!);
        }
        return;
      }
      if (widget.onAudio != null) {
        await widget.onAudio!(clip.bytes, clip.mimeType);
      }
      if (widget.onTranscribe != null) {
        final text = await widget.onTranscribe!(clip.bytes, clip.fileName);
        if (mounted && text.trim().isNotEmpty) {
          widget.onDraft?.call(text.trim());
        }
      }
    } catch (error) {
      await widget.onCaptureError?.call('$error');
    } finally {
      if (mounted) setState(() => _submitting = false);
    }
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _recorder.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final palette = UiColors.of(context);
    return ListenableBuilder(
      listenable: _recorder,
      builder: (context, _) {
        final busy = _recorder.isBusy || _submitting;
        final recording = _recorder.isRecording;
        final fg = recording ? palette.error : palette.muted;
        return Semantics(
          button: true,
          label: widget.label ?? (recording ? 'Stop recording' : 'Voice input'),
          child: NakedButton(
            onPressed: widget.enabled && !busy
                ? () => unawaited(_toggle())
                : null,
            child: Padding(
              padding: const EdgeInsets.all(6),
              child: Icon(
                recording ? LucideIcons.square : LucideIcons.mic,
                size: 16,
                color: widget.enabled ? fg : palette.subtle,
              ),
            ),
          ),
        );
      },
    );
  }
}
