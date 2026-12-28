import 'dart:async';
import 'dart:convert';

import 'package:flutter/widgets.dart';
import 'package:web_socket_channel/web_socket_channel.dart';

import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/media/ic_lottie.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_status_pill.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_text_box.dart';

/// ChatGPT-style inline Voice-to-Voice ("Call Ino") overlay connected to
/// Kernel's `/ai/talk` WebSocket + active Chat conversation turn pipeline.
final class ChatVoiceCallSheet extends StatefulWidget {
  const ChatVoiceCallSheet({
    super.key,
    required this.talkUri,
    required this.isAssistantSpeaking,
    required this.lastReplyPreview,
    required this.onSendUtterance,
    required this.onInterrupt,
    required this.onEndCall,
  });

  final Uri? talkUri;
  final bool isAssistantSpeaking;
  final String lastReplyPreview;
  final ValueChanged<String> onSendUtterance;
  final VoidCallback onInterrupt;
  final VoidCallback onEndCall;

  @override
  State<ChatVoiceCallSheet> createState() => _ChatVoiceCallSheetState();
}

final class _ChatVoiceCallSheetState extends State<ChatVoiceCallSheet> {
  final TextEditingController _utterance = TextEditingController();
  WebSocketChannel? _channel;
  StreamSubscription<dynamic>? _sub;
  bool _muted = false;
  String _stateLabel = 'Connecting';
  bool _connected = false;

  @override
  void initState() {
    super.initState();
    _connect();
  }

  void _connect() {
    final uri = widget.talkUri;
    if (uri == null) return;
    try {
      final ch = WebSocketChannel.connect(uri);
      _channel = ch;
      _sub = ch.stream.listen(
        (raw) {
          if (!mounted || raw is! String) return;
          try {
            final map = jsonDecode(raw);
            if (map is Map && map['type'] == 'state') {
              setState(() {
                _connected = true;
                _stateLabel = '${map['state'] ?? 'Listening'}';
              });
            }
          } catch (_) {}
        },
        onError: (_) {
          if (mounted) {
            setState(() {
              _connected = false;
              _stateLabel = 'Disconnected';
            });
          }
        },
        onDone: () {
          if (mounted) {
            setState(() {
              _connected = false;
              _stateLabel = 'Ended';
            });
          }
        },
      );
    } catch (_) {
      _stateLabel = 'Ready';
    }
  }

  void _sendControl(String type) {
    try {
      _channel?.sink.add(jsonEncode({'type': type}));
    } catch (_) {}
  }

  void _submitUtterance() {
    final text = _utterance.text.trim();
    if (text.isEmpty) return;
    _utterance.clear();
    setState(() => _stateLabel = 'Thinking');
    widget.onSendUtterance(text);
  }

  @override
  void dispose() {
    _sendControl('end');
    unawaited(_sub?.cancel());
    unawaited(_channel?.sink.close());
    _utterance.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final status = _muted
        ? 'Microphone Muted'
        : widget.isAssistantSpeaking
        ? 'Assistant Speaking…'
        : _stateLabel;

    return Container(
      padding: EdgeInsets.all(t.space.p20),
      decoration: BoxDecoration(
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(18),
        border: Border.all(color: t.colors.accent),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p14,
        children: [
          Row(
            spacing: t.space.p10,
            children: [
              const IcLottie(
                asset: 'assets/lottie/mascots/ino/ino_idle.json',
                width: 44,
                height: 44,
                semanticsLabel: 'Assistant voice call',
              ),
              Expanded(
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.start,
                  spacing: 2,
                  children: [
                    Text('Voice Call · Assistant', style: t.type.h3),
                    Text(status, style: t.type.caption),
                  ],
                ),
              ),
              IcStatusPill(
                label: !_connected
                    ? _stateLabel
                    : _muted
                    ? 'Muted'
                    : 'Live',
                tone: !_connected
                    ? IcStatusTone.neutral
                    : _muted
                    ? IcStatusTone.neutral
                    : IcStatusTone.done,
              ),
            ],
          ),
          if (widget.lastReplyPreview.isNotEmpty)
            Container(
              padding: EdgeInsets.all(t.space.p10),
              decoration: BoxDecoration(
                color: t.colors.recessed,
                borderRadius: BorderRadius.circular(t.radii.button),
                border: Border.all(color: t.colors.border),
              ),
              child: Text(
                widget.lastReplyPreview,
                maxLines: 3,
                overflow: TextOverflow.ellipsis,
                style: t.type.bodyMuted,
              ),
            ),
          Row(
            spacing: t.space.p8,
            children: [
              Expanded(
                child: IcTextBox(
                  semanticsId: 'chat/voice:utterance',
                  controller: _utterance,
                  placeholder: 'Speak or type a voice turn…',
                  onSubmitted: (_) => _submitUtterance(),
                ),
              ),
              IcButton(
                semanticsId: 'chat/voice:send',
                label: 'Speak',
                icon: 'send',
                size: IcControlSize.sm,
                tone: IcButtonTone.primary,
                onPressed: _submitUtterance,
              ),
            ],
          ),
          Row(
            mainAxisAlignment: MainAxisAlignment.center,
            spacing: t.space.p10,
            children: [
              IcButton(
                semanticsId: 'chat/voice:mute',
                label: _muted ? 'Unmute' : 'Mute',
                icon: _muted ? 'mic-off' : 'mic',
                size: IcControlSize.sm,
                tone: IcButtonTone.secondary,
                onPressed: () => setState(() => _muted = !_muted),
              ),
              if (widget.isAssistantSpeaking)
                IcButton(
                  semanticsId: 'chat/voice:interrupt',
                  label: 'Interrupt',
                  icon: 'hand',
                  size: IcControlSize.sm,
                  tone: IcButtonTone.secondary,
                  onPressed: () {
                    _sendControl('barge_in');
                    widget.onInterrupt();
                  },
                ),
              IcButton(
                semanticsId: 'chat/voice:end',
                label: 'End Call',
                icon: 'phone-off',
                size: IcControlSize.sm,
                tone: IcButtonTone.danger,
                onPressed: () {
                  _sendControl('end');
                  widget.onEndCall();
                },
              ),
            ],
          ),
        ],
      ),
    );
  }
}
