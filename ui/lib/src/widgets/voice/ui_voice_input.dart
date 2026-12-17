import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:path_provider/path_provider.dart';
import 'package:record/record.dart';

import '../../core/host_environment.dart';
import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';

import 'voice_file_io.dart'
    if (dart.library.js_interop) 'voice_file_web.dart'
    as voice_file;

/// Recording produces a draft. Only the conversation's Send action submits it.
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

  /// Records while the button is held and finishes on release (a messenger
  /// voice note); a tap alone does nothing but say so.
  final bool holdToRecord;
  final Future<String> Function(Uint8List audio, String fileName)? onTranscribe;
  final ValueChanged<String>? onDraft;
  // Receives the raw recording instead of a transcript, for hosts that transcribe elsewhere.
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
  AudioRecorder? _recorder;
  bool _recording = false, _busy = false;
  String? _path;
  Timer? _timer;
  int _seconds = 0, _generation = 0;

  AudioRecorder _ensureRecorder() => _recorder ??= AudioRecorder();

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state != AppLifecycleState.resumed && (_recording || _busy)) {
      unawaited(_cancel());
    }
  }

  @override
  void didUpdateWidget(covariant UiVoiceInput oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.enabled && !widget.enabled) unawaited(_cancel());
  }

  Future<void> _cancel() async {
    final generation = ++_generation;
    _timer?.cancel();
    final path = _path;
    _path = null;
    Object? failure;
    try {
      await _recorder?.cancel();
      await widget.onCancel?.call();
    } catch (error) {
      failure = error;
    } finally {
      try {
        if (path != null) await voice_file.deleteVoiceFile(path);
      } catch (error) {
        failure ??= error;
      } finally {
        if (mounted && generation == _generation) {
          setState(() {
            _recording = false;
            _busy = false;
          });
          if (failure != null) {
            ScaffoldMessenger.of(context).showSnackBar(
              SnackBar(
                content: Text(
                  'Could not finish cancelling recording: $failure',
                ),
              ),
            );
          }
        }
      }
    }
  }

  Future<void> _toggle() async {
    final generation = ++_generation;
    final onDraft = widget.onDraft;
    final transcribe = widget.onTranscribe;
    final onAudio = widget.onAudio;
    setState(() => _busy = true);
    try {
      final recorder = _ensureRecorder();
      if (_recording) {
        _timer?.cancel();
        final path = await recorder.stop();
        if (mounted) setState(() => _recording = false);
        if (path == null) {
          throw StateError('The recording did not produce audio.');
        }
        _path = path;
        try {
          final bytes = Uint8List.fromList(
            await voice_file.readVoiceBytes(path),
          );
          if (bytes.isEmpty) throw StateError('The recording was empty.');
          if (bytes.length > 8 * 1024 * 1024) {
            throw StateError(
              'The recording exceeds 8 MiB. Try a shorter recording.',
            );
          }
          if (!mounted || generation != _generation) return;
          if (onAudio != null) {
            await onAudio(bytes, 'audio/wav');
            return;
          }
          final draft = await transcribe!(bytes, 'voice.wav');
          if (mounted && generation == _generation) {
            if (draft.trim().isEmpty) {
              throw StateError('No speech was detected. Try again.');
            }
            onDraft?.call(draft);
          }
        } finally {
          // A cancelled transcription can finish after a new recording starts.
          // Clean only the completed capture, never the new generation's path.
          await voice_file.deleteVoiceFile(path);
          if (_path == path) _path = null;
        }
      } else {
        if (!await recorder.hasPermission()) {
          throw StateError('Microphone permission was denied.');
        }
        if (!await recorder.isEncoderSupported(AudioEncoder.wav)) {
          throw StateError('WAV recording is unavailable on this device.');
        }
        final directory = kIsWeb
            ? ''
            : IntoChatOSHostEnv.isSovereignBareMetal()
            ? await voice_file.ensureSovereignVoiceTempDir(
                IntoChatOSHostEnv.resolveSovereignRuntimeDir(),
              )
            : (await getTemporaryDirectory()).path;
        if (!mounted || generation != _generation) return;
        await widget.onBegin?.call();
        if (!mounted || generation != _generation) return;
        _path = voice_file.joinVoicePath(
          directory,
          'workspace_voice_${DateTime.now().microsecondsSinceEpoch}.wav',
        );
        await recorder.start(
          const RecordConfig(
            encoder: AudioEncoder.wav,
            sampleRate: 16000,
            numChannels: 1,
          ),
          path: _path!,
        );
        if (!mounted || generation != _generation) {
          await recorder.cancel();
          return;
        }
        setState(() {
          _recording = true;
          _seconds = 0;
        });
        _timer = Timer.periodic(const Duration(seconds: 1), (_) {
          if (!mounted) return;
          setState(() => _seconds++);
          if (_seconds >= 120 && !_busy) unawaited(_toggle());
        });
      }
    } catch (error) {
      if (mounted && generation == _generation) {
        try {
          await widget.onCaptureError?.call('$error');
        } catch (_) {}
        if (!mounted) return;
        ScaffoldMessenger.of(context)
            .showSnackBar(SnackBar(content: Text('Voice: $error')));
      }
    } finally {
      if (mounted && generation == _generation) setState(() => _busy = false);
    }
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _generation++;
    _timer?.cancel();
    final path = _path;
    final recorder = _recorder;
    _recorder = null;
    if (recorder != null || path != null) {
      unawaited(() async {
        try {
          await recorder?.dispose();
        } catch (_) {
          // Ignore platform disposal failures during teardown.
        } finally {
          if (path != null) await voice_file.deleteVoiceFile(path);
        }
      }());
    }
    super.dispose();
  }

  bool get _canRecord =>
      widget.enabled &&
      (widget.onTranscribe != null || widget.onAudio != null) &&
      !_busy;

  Widget _buildHoldButton() {
    final c = UiColors.of(context);
    return Tooltip(
      message: _busy
          ? 'Sending…'
          : _recording
          ? 'Release to send'
          : widget.label ?? 'Hold to record a voice note',
      child: GestureDetector(
        key: const Key('workspace_voice_hold'),
        onLongPressStart: _canRecord && !_recording ? (_) => _toggle() : null,
        onLongPressEnd: (_) {
          if (_recording && !_busy) unawaited(_toggle());
        },
        child: Container(
          width: 38,
          height: 38,
          decoration: BoxDecoration(
            color: _recording ? c.error : c.accent,
            borderRadius: BorderRadius.circular(UiRadius.button),
          ),
          child: Center(
            child: _busy
                ? WorkingSpinner(size: 16, color: c.onAccent)
                : _recording
                ? UiLottie(
                    asset: 'assets/lottie/ino_listening.json',
                    width: 22,
                    height: 22,
                    fallbackIcon: 'audioLines',
                    fallbackColor: c.onAccent,
                  )
                : Icon(LucideIcons.mic, size: 18, color: c.onAccent),
          ),
        ),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        if (widget.holdToRecord) ...[
          if (_recording)
            Padding(
              padding: const EdgeInsets.only(right: 8),
              child: Text(
                '${_seconds ~/ 60}:${(_seconds % 60).toString().padLeft(2, '0')}',
                style: UiType.tabularStyle(
                  12.5,
                  weight: FontWeight.w600,
                  color: c.error,
                ),
              ),
            ),
          _buildHoldButton(),
        ] else ...[
          if (_recording) ...[
            Text(
              '${_seconds ~/ 60}:${(_seconds % 60).toString().padLeft(2, '0')}',
              style: UiType.tabularStyle(
                12.5,
                weight: FontWeight.w600,
                color: c.error,
              ),
            ),
            const SizedBox(width: 4),
            UiMixIconButton(
              tooltip: 'Cancel recording',
              onPressed: _cancel,
              icon: LucideIcons.x,
              size: 32,
              iconSize: 16,
            ),
            const SizedBox(width: 2),
          ],
          UiMixIconButton(
            key: const Key('workspace_voice'),
            tooltip: _busy
                ? 'Transcribing…'
                : _recording
                ? 'Stop recording and edit transcript'
                : widget.label ?? 'Record a voice draft',
            size: 38,
            iconSize: 18,
            active: _recording || _busy,
            onPressed:
                widget.enabled &&
                    (widget.onTranscribe != null || widget.onAudio != null) &&
                    !_busy
                ? _toggle
                : null,
            icon: _busy
                ? LucideIcons.loaderCircle
                : (_recording ? LucideIcons.circleStop : LucideIcons.mic),
          ),
        ],
      ],
    );
  }
}
