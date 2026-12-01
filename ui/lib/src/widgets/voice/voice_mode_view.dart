import 'dart:async';
import 'dart:math' as math;
import 'dart:typed_data';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../design/patterns/patterns.dart' show UiInoTile;
import '../../theme/ui_colors.dart';
import '../../theme/ui_theme.dart';
import '../../theme/ui_tokens.dart';
import 'audio_out.dart';
import 'mic_stream.dart';
import 'talk_socket.dart';

/// A voice call over the `/ai/talk` WebSocket: avatar, timer, waveform,
/// captions, live tool chips, a transcript rail and call controls, drawn over
/// the thread it belongs to.
class VoiceModeView extends StatefulWidget {
  const VoiceModeView({
    super.key,
    required this.connect,
    required this.mic,
    required this.out,
    required this.callTitle,
    this.onClose,
  });

  /// Who the call is with.
  final String callTitle;

  final Future<TalkSocket> Function() connect;
  final MicStream mic;
  final AudioOut out;

  /// Invoked when the user ends the call (End button or `Esc`).
  /// Falls back to `Navigator.of(context).maybePop()` when omitted.
  final VoidCallback? onClose;

  @override
  State<VoiceModeView> createState() => _VoiceModeViewState();
}

final class _ActiveToolCall {
  const _ActiveToolCall({
    required this.callId,
    required this.name,
    required this.status,
    this.label,
  });

  final String callId;
  final String name;
  final TalkToolStatus status;
  final String? label;

  String get keyId => callId.isNotEmpty ? callId : name;

  String get displayText {
    final trimmed = label?.trim();
    if (trimmed != null && trimmed.isNotEmpty) return trimmed;
    if (name.isNotEmpty) return name;
    return callId;
  }
}

class _VoiceModeViewState extends State<VoiceModeView> {
  static const int _replySampleRate = 24000;
  static const int _maxToolChips = 8;

  TalkSocket? _socket;
  StreamSubscription<TalkEvent>? _eventsSub;
  StreamSubscription<Uint8List>? _audioSub;
  StreamSubscription<Uint8List>? _micSub;

  TalkPhase _phase = TalkPhase.listening;
  double _micLevel = 0.0;
  double _ttsLevel = 0.0;
  String _heard = '';
  String _reply = '';
  String? _error;
  final List<_ActiveToolCall> _tools = <_ActiveToolCall>[];
  // The running transcript (speaker, line), and the call controls.
  final List<(String, String)> _transcript = <(String, String)>[];
  final Stopwatch _callClock = Stopwatch();
  Timer? _callTicker;
  bool _muted = false;
  bool _speakerOff = false;
  bool _captions = true;
  bool _closing = false;
  bool _tornDown = false;

  @override
  void initState() {
    super.initState();
    _callClock.start();
    _callTicker = Timer.periodic(const Duration(seconds: 1), (_) {
      if (mounted && !_closing) setState(() {});
    });
    unawaited(_start());
  }

  Future<void> _start() async {
    try {
      await widget.out.start(_replySampleRate);
      if (_closing || !mounted) {
        await widget.out.stop();
        return;
      }

      final socket = await widget.connect();
      if (_closing || !mounted) {
        await socket.close();
        await widget.out.stop();
        return;
      }

      _socket = socket;
      _eventsSub = socket.events.listen(_onEvent, onError: _onError);
      _audioSub = socket.audio.listen(_onAudio, onError: _onError);

      final micStream = await widget.mic.start();
      if (_closing || !mounted) {
        await widget.mic.stop();
        await _teardown();
        return;
      }
      _micSub = micStream.listen(_onMicFrame, onError: _onError);
    } catch (error) {
      if (mounted && !_closing) {
        setState(() => _error = '$error');
      }
    }
  }

  void _onMicFrame(Uint8List pcm16) {
    if (_closing) return;
    if (!_muted) _socket?.send(pcm16);
    final rms = _muted ? 0.0 : _pcm16Rms(pcm16);
    final smoothed = (_micLevel * 0.55 + rms * 0.45).clamp(0.0, 1.0);
    if ((smoothed - _micLevel).abs() > 0.01 && mounted) {
      setState(() => _micLevel = smoothed);
    }
  }

  void _onAudio(Uint8List pcm16) {
    if (_closing) return;
    if (!_speakerOff) widget.out.push(pcm16);
    final rms = _pcm16Rms(pcm16);
    final smoothed = (_ttsLevel * 0.55 + rms * 0.45).clamp(0.0, 1.0);
    if ((smoothed - _ttsLevel).abs() > 0.01 && mounted) {
      setState(() => _ttsLevel = smoothed);
    }
  }

  void _onEvent(TalkEvent event) {
    if (_closing || !mounted) return;
    switch (event) {
      case TalkStateEvent(:final state):
        setState(() => _phase = state);
      case TalkHeardEvent(:final text):
        setState(() {
          _heard = text;
          _reply = '';
          _tools.clear();
          if (text.trim().isNotEmpty) _transcript.add(('You', text.trim()));
        });
      case TalkReplyEvent(:final text):
        setState(() {
          _reply = '$_reply$text';
          final speaker = widget.callTitle;
          if (_transcript.isNotEmpty && _transcript.last.$1 == speaker) {
            _transcript[_transcript.length - 1] = (speaker, _reply.trim());
          } else if (_reply.trim().isNotEmpty) {
            _transcript.add((speaker, _reply.trim()));
          }
        });
      case TalkToolEvent():
        setState(() => _upsertTool(event));
      case TalkCancelEvent():
        widget.out.flush();
        setState(() {
          _phase = TalkPhase.listening;
          _tools.removeWhere((t) => t.status == TalkToolStatus.running);
        });
      case TalkErrorEvent(:final message):
        widget.out.flush();
        setState(() => _error = message);
    }
  }

  void _upsertTool(TalkToolEvent event) {
    final existingIndex = event.callId.isNotEmpty
        ? _tools.indexWhere((t) => t.callId == event.callId)
        : _tools.lastIndexWhere(
            (t) => t.name == event.name && t.status == TalkToolStatus.running,
          );
    final next = _ActiveToolCall(
      callId: event.callId,
      name: event.name.isNotEmpty
          ? event.name
          : (existingIndex >= 0 ? _tools[existingIndex].name : ''),
      status: event.status,
      label:
          event.label ??
          (existingIndex >= 0 ? _tools[existingIndex].label : null),
    );
    if (existingIndex >= 0) {
      _tools[existingIndex] = next;
    } else {
      _tools.add(next);
      while (_tools.length > _maxToolChips) {
        final finishedIdx = _tools.indexWhere(
          (t) => t.status != TalkToolStatus.running,
        );
        _tools.removeAt(finishedIdx >= 0 ? finishedIdx : 0);
      }
    }
  }

  void _onError(Object error) {
    if (_closing || !mounted) return;
    widget.out.flush();
    setState(() => _error = '$error');
  }

  Future<void> _teardown() async {
    if (_tornDown) return;
    _tornDown = true;
    final micSub = _micSub;
    final eventsSub = _eventsSub;
    final audioSub = _audioSub;
    final socket = _socket;
    _micSub = null;
    _eventsSub = null;
    _audioSub = null;
    _socket = null;
    _tools.clear();

    // Kick off cancellations and stops immediately in the current turn so
    // `end`, mic stop, and audio stop run before any async suspension.
    final futures = <Future<void>>[
      if (micSub != null) micSub.cancel().catchError((Object _) {}),
      if (eventsSub != null) eventsSub.cancel().catchError((Object _) {}),
      if (audioSub != null) audioSub.cancel().catchError((Object _) {}),
      Future<void>.sync(widget.mic.stop).catchError((Object _) {}),
      if (socket != null) socket.close().catchError((Object _) {}),
      Future<void>.sync(widget.out.stop).catchError((Object _) {}),
    ];
    await Future.wait(futures);
  }

  void _close() {
    if (_closing) return;
    _closing = true;
    unawaited(_teardown());
    final onClose = widget.onClose;
    if (onClose != null) {
      onClose();
    } else if (mounted) {
      unawaited(Navigator.of(context).maybePop());
    }
  }

  @override
  void dispose() {
    _closing = true;
    _callTicker?.cancel();
    unawaited(_teardown());
    super.dispose();
  }

  static double _pcm16Rms(Uint8List bytes) {
    final samples = bytes.length ~/ 2;
    if (samples == 0) return 0.0;
    final view = ByteData.sublistView(bytes);
    var sumSquares = 0.0;
    for (var i = 0; i < samples; i++) {
      final sample = view.getInt16(i * 2, Endian.little) / 32768.0;
      sumSquares += sample * sample;
    }
    return math.sqrt(sumSquares / samples).clamp(0.0, 1.0);
  }

  String get _phaseLabel => switch (_phase) {
    TalkPhase.listening => 'Listening',
    TalkPhase.thinking => 'Thinking',
    TalkPhase.speaking => 'Speaking',
  };

  double get _activeLevel {
    if (_error != null) return 0.0;
    return math.max(_micLevel, _ttsLevel);
  }

  Widget _buildToolChips(
    UiColors c,
    UiTokens tokens, {
    WrapAlignment alignment = WrapAlignment.start,
  }) {
    return Wrap(
      alignment: alignment,
      spacing: 6,
      runSpacing: 6,
      children: [
        for (final tool in _tools)
          _VoiceToolChip(tool: tool, colors: c, tokens: tokens),
      ],
    );
  }

  String get _callDuration {
    final s = _callClock.elapsed.inSeconds;
    return '${(s ~/ 60).toString().padLeft(2, '0')}:${(s % 60).toString().padLeft(2, '0')}';
  }

  Widget _callControl({
    required String keyName,
    required IconData icon,
    required String label,
    required VoidCallback onTap,
    bool on = false,
    bool danger = false,
  }) {
    final c = UiColors.of(context);
    final bg = danger ? c.error : c.onInk.withValues(alpha: on ? 0.18 : 0.10);
    final fg = c.onInk;
    return Column(
      mainAxisSize: MainAxisSize.min,
      children: [
        Semantics(
          button: true,
          toggled: danger ? null : on,
          label: label,
          child: Material(
            color: bg,
            shape: const CircleBorder(),
            child: InkWell(
              key: ValueKey('voice-call-$keyName'),
              customBorder: const CircleBorder(),
              onTap: onTap,
              child: SizedBox(
                width: 54,
                height: 54,
                child: Icon(icon, color: fg, size: 22),
              ),
            ),
          ),
        ),
        const SizedBox(height: 5),
        Text(
          label,
          style: UiType.textStyle(12, color: c.onInk.withValues(alpha: 0.7)),
        ),
      ],
    );
  }

  // The call with Ino: centre stage (avatar, timer, waveform, live tool chips,
  // the caption of what is being said, controls) and a transcript rail.
  Widget _buildCallBody(UiColors c, UiTokens tokens, BoxConstraints box) {
    final title = widget.callTitle;
    final speaking = _phase == TalkPhase.speaking;
    final caption = speaking || _reply.isNotEmpty
        ? (title, _reply)
        : ('You', _heard);
    final level = _activeLevel;
    final wide = box.maxWidth >= 720;
    final stage = Column(
      mainAxisAlignment: MainAxisAlignment.center,
      children: [
        DecoratedBox(
          decoration: BoxDecoration(
            borderRadius: BorderRadius.circular(28),
            boxShadow: [
              BoxShadow(
                // Accent on the ink stage: the ink-safe accent keeps AA in light mode too (DESIGN 1.6).
                color: c.accentOnInk.withValues(alpha: 0.18),
                spreadRadius: 6 + level * 12,
              ),
            ],
          ),
          child: const UiInoTile(size: 96),
        ),
        const SizedBox(height: 14),
        Text(
          title,
          style: UiType.textStyle(20, weight: FontWeight.w600, color: c.onInk),
        ),
        Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(
              _error != null ? LucideIcons.circleAlert : LucideIcons.phone,
              size: 14,
              color: _error != null ? c.error : c.onInk.withValues(alpha: 0.7),
            ),
            const SizedBox(width: 6),
            Flexible(
              child: Text(
                key: const ValueKey('voice-call-status'),
                textAlign: TextAlign.center,
                _error != null
                    ? 'Call trouble: $_error'
                    : 'On call · $_callDuration · $_phaseLabel',
                style: UiType.textStyle(
                  13,
                  color: c.onInk.withValues(alpha: 0.7),
                ),
              ),
            ),
          ],
        ),
        const SizedBox(height: 12),
        SizedBox(
          height: 48,
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              for (var i = 0; i < 14; i++)
                Container(
                  width: 4,
                  margin: const EdgeInsets.symmetric(horizontal: 2),
                  // Each bar moves on its own phase, so the line breathes with the voice.
                  height:
                      6 +
                      40 *
                          (0.12 + level) *
                          (0.5 +
                                  0.5 *
                                      math.sin(
                                        _callClock.elapsedMilliseconds / 140 +
                                            i * 0.9,
                                      ))
                              .abs(),
                  decoration: BoxDecoration(
                    color: c.accentOnInk,
                    borderRadius: BorderRadius.circular(2),
                  ),
                ),
            ],
          ),
        ),
        if (_tools.isNotEmpty) ...[
          const SizedBox(height: 12),
          _buildToolChips(c, tokens, alignment: WrapAlignment.center),
        ],
        if (_captions && caption.$2.trim().isNotEmpty) ...[
          const SizedBox(height: 14),
          Container(
            key: const ValueKey('voice-call-caption'),
            constraints: const BoxConstraints(maxWidth: 520),
            padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 10),
            decoration: BoxDecoration(
              color: c.onInk.withValues(alpha: 0.06),
              borderRadius: BorderRadius.circular(UiRadius.card),
            ),
            child: Column(
              children: [
                Text(
                  caption.$1,
                  style: UiType.textStyle(
                    12,
                    color: c.onInk.withValues(alpha: 0.7),
                  ),
                ),
                const SizedBox(height: 2),
                Text(
                  caption.$2.trim(),
                  textAlign: TextAlign.center,
                  style: UiType.textStyle(15, color: c.onInk, height: 1.5),
                ),
              ],
            ),
          ),
        ],
        const SizedBox(height: 16),
        Wrap(
          spacing: 18,
          runSpacing: 12,
          alignment: WrapAlignment.center,
          children: [
            _callControl(
              keyName: 'mute',
              icon: _muted ? Icons.mic_off : Icons.mic,
              label: _muted ? 'Unmute' : 'Mute',
              on: _muted,
              onTap: () => setState(() => _muted = !_muted),
            ),
            _callControl(
              keyName: 'speaker',
              icon: _speakerOff ? Icons.volume_off : Icons.volume_up,
              label: 'Speaker',
              on: !_speakerOff,
              onTap: () {
                setState(() => _speakerOff = !_speakerOff);
                if (_speakerOff) widget.out.flush();
              },
            ),
            _callControl(
              keyName: 'captions',
              icon: Icons.closed_caption,
              label: 'Captions',
              on: _captions,
              onTap: () => setState(() => _captions = !_captions),
            ),
            _callControl(
              keyName: 'end',
              icon: Icons.call_end,
              label: 'End',
              danger: true,
              onTap: _close,
            ),
          ],
        ),
      ],
    );
    final rail = Container(
      key: const ValueKey('voice-call-transcript'),
      width: wide ? 330 : double.infinity,
      padding: const EdgeInsets.all(14),
      decoration: BoxDecoration(
        color: c.onInk.withValues(alpha: 0.04),
        border: Border(
          left: BorderSide(color: c.onInk.withValues(alpha: 0.08)),
        ),
      ),
      child: ListView(
        children: [
          Text(
            'TRANSCRIPT',
            style: UiType.textStyle(
              12,
              weight: FontWeight.w600,
              color: c.onInk.withValues(alpha: 0.7),
            ),
          ),
          const SizedBox(height: 8),
          for (final (speaker, line) in _transcript)
            Padding(
              padding: const EdgeInsets.only(bottom: 14),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    speaker,
                    style: UiType.textStyle(
                      12,
                      weight: FontWeight.w600,
                      color: speaker == widget.callTitle
                          ? c.accentOnInk
                          : c.onInk.withValues(alpha: 0.7),
                    ),
                  ),
                  const SizedBox(height: 2),
                  Text(
                    line,
                    style: UiType.textStyle(
                      14,
                      color: c.onInk.withValues(alpha: 0.92),
                      height: 1.5,
                    ),
                  ),
                ],
              ),
            ),
        ],
      ),
    );
    return Container(
      key: const ValueKey('voice-call'),
      decoration: BoxDecoration(color: c.ink),
      child: wide
          ? Row(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Expanded(
                  child: LayoutBuilder(
                    builder: (context, area) => SingleChildScrollView(
                      child: ConstrainedBox(
                        constraints: BoxConstraints(minHeight: area.maxHeight),
                        child: Center(
                          child: Padding(
                            padding: const EdgeInsets.all(20),
                            child: stage,
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
                rail,
              ],
            )
          : Column(
              children: [
                Expanded(
                  child: SingleChildScrollView(
                    child: Padding(
                      padding: const EdgeInsets.all(20),
                      child: stage,
                    ),
                  ),
                ),
                SizedBox(height: 160, child: rail),
              ],
            ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return CallbackShortcuts(
      bindings: {const SingleActivator(LogicalKeyboardKey.escape): _close},
      child: Focus(
        autofocus: true,
        child: Semantics(
          container: true,
          label: 'Voice call with ${widget.callTitle}',
          child: LayoutBuilder(
            builder: (context, box) => _buildCallBody(c, tokens, box),
          ),
        ),
      ),
    );
  }
}

final class _VoiceToolChip extends StatelessWidget {
  const _VoiceToolChip({
    required this.tool,
    required this.colors,
    required this.tokens,
  });

  final _ActiveToolCall tool;
  final UiColors colors;
  final UiTokens tokens;

  @override
  Widget build(BuildContext context) {
    final (Color fg, Color bg, Color border) = switch (tool.status) {
      TalkToolStatus.running => (
        colors.working,
        colors.workingBg,
        colors.working.withValues(alpha: 0.28),
      ),
      TalkToolStatus.done => (
        colors.done,
        colors.doneBg,
        colors.done.withValues(alpha: 0.28),
      ),
      TalkToolStatus.failed => (
        colors.error,
        colors.errorBg,
        colors.error.withValues(alpha: 0.3),
      ),
    };

    final Widget indicator = switch (tool.status) {
      TalkToolStatus.running => SizedBox(
        width: 11,
        height: 11,
        child: CircularProgressIndicator(
          strokeWidth: 1.75,
          valueColor: AlwaysStoppedAnimation<Color>(fg),
        ),
      ),
      TalkToolStatus.done => Icon(LucideIcons.check, size: 12, color: fg),
      TalkToolStatus.failed => Icon(
        LucideIcons.circleAlert,
        size: 12,
        color: fg,
      ),
    };

    return Semantics(
      container: true,
      label: '${tool.displayText}, ${tool.status.name}',
      child: Container(
        key: ValueKey('voice-tool-chip:${tool.keyId}'),
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
        decoration: BoxDecoration(
          color: bg,
          borderRadius: BorderRadius.circular(tokens.pill),
          border: Border.all(color: border),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            indicator,
            const SizedBox(width: 6),
            Flexible(
              child: Text(
                tool.displayText,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: UiType.textStyle(12, weight: FontWeight.w500, color: fg),
              ),
            ),
          ],
        ),
      ),
    );
  }
}
