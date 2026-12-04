import 'dart:async';

import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import 'call_api.dart';
import 'direct_webrtc_voice_controller.dart';

/// 100% Python-free Direct WebRTC voice call overlay for 1:1 Voice-to-Voice with Ino.
class DirectWebRtcCallView extends StatefulWidget {
  const DirectWebRtcCallView({
    super.key,
    required this.api,
    required this.callTitle,
    this.onBrainTurn,
    this.onClose,
  });

  final CallApi api;
  final String callTitle;
  final Future<String> Function(String request)? onBrainTurn;
  final VoidCallback? onClose;

  @override
  State<DirectWebRtcCallView> createState() => _DirectWebRtcCallViewState();
}

class _DirectWebRtcCallViewState extends State<DirectWebRtcCallView> {
  late final DirectWebRtcVoiceController _controller;
  bool _connecting = true;
  String? _error;

  @override
  void initState() {
    super.initState();
    _controller = DirectWebRtcVoiceController(onBrainTurn: widget.onBrainTurn)
      ..addListener(_onChanged);
    unawaited(_start());
  }

  void _onChanged() {
    if (mounted) setState(() {});
  }

  Future<void> _start() async {
    try {
      final ticket = await widget.api.mintRealtimeSession();
      await _controller.connect(ticket);
    } catch (error) {
      if (mounted) setState(() => _error = '$error');
    } finally {
      if (mounted) setState(() => _connecting = false);
    }
  }

  Future<void> _endCall() async {
    await _controller.disconnect();
    if (widget.onClose != null) {
      widget.onClose!();
    } else if (mounted) {
      await Navigator.of(context).maybePop();
    }
  }

  @override
  void dispose() {
    _controller.removeListener(_onChanged);
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    return Scaffold(
      appBar: AppBar(
        title: Text(widget.callTitle),
        automaticallyImplyLeading: false,
      ),
      body: Padding(
        padding: const EdgeInsets.all(20),
        child: Column(
          children: [
            if (_connecting) const LinearProgressIndicator(),
            if (_error != null)
              Padding(
                padding: const EdgeInsets.only(bottom: 12),
                child: Text(_error!, style: TextStyle(color: theme.colorScheme.error)),
              ),
            Expanded(
              child: ListView.builder(
                itemCount: _controller.transcript.length,
                itemBuilder: (context, index) {
                  final (speaker, text) = _controller.transcript[index];
                  return ListTile(
                    dense: true,
                    title: Text(speaker, style: theme.textTheme.labelMedium),
                    subtitle: Text(text),
                  );
                },
              ),
            ),
            Row(
              mainAxisAlignment: MainAxisAlignment.center,
              children: [
                IconButton.filledTonal(
                  onPressed: _controller.isConnected ? _controller.toggleMute : null,
                  icon: Icon(_controller.isMuted ? LucideIcons.micOff : LucideIcons.mic),
                  tooltip: _controller.isMuted ? 'Unmute' : 'Mute',
                ),
                const SizedBox(width: 16),
                FilledButton.icon(
                  style: FilledButton.styleFrom(backgroundColor: theme.colorScheme.error),
                  onPressed: _endCall,
                  icon: const Icon(LucideIcons.phoneOff),
                  label: const Text('End Call'),
                ),
              ],
            ),
          ],
        ),
      ),
    );
  }
}
