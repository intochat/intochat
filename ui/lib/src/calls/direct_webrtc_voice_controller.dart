import 'dart:async';
import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:flutter_webrtc/flutter_webrtc.dart';
import 'package:http/http.dart' as http;

/// Ephemeral WebRTC session ticket returned by `POST /ai/calls/realtime-session`.
final class RealtimeWebRtcTicket {
  const RealtimeWebRtcTicket({
    required this.clientSecret,
    required this.model,
    required this.voice,
    required this.realtimeUrl,
  });

  final String clientSecret;
  final String model;
  final String voice;
  final String realtimeUrl;

  factory RealtimeWebRtcTicket.fromJson(Map<String, dynamic> json) {
    return RealtimeWebRtcTicket(
      clientSecret: json['clientSecret'] as String,
      model: json['model'] as String,
      voice: json['voice'] as String,
      realtimeUrl: json['realtimeUrl'] as String,
    );
  }
}

/// 100% Python-free Direct WebRTC voice controller for 1:1 Voice-to-Voice with Ino.
///
/// Connects Flutter directly to OpenAI Realtime over WebRTC (`flutter_webrtc`) with
/// hardware AEC/NS/AGC, and handles transcripts + `run_brain_turn` tool calls over
/// the `oai-events` WebRTC DataChannel.
class DirectWebRtcVoiceController extends ChangeNotifier {
  DirectWebRtcVoiceController({this.onBrainTurn, http.Client? httpClient})
      : _http = httpClient ?? http.Client();

  /// Callback to execute `run_brain_turn` against the IntoChat.OS C# kernel.
  final Future<String> Function(String request)? onBrainTurn;
  final http.Client _http;

  RTCPeerConnection? _pc;
  MediaStream? _localStream;
  RTCDataChannel? _eventsChannel;
  bool _connected = false;
  bool _muted = false;
  final List<(String speaker, String text)> _transcript = [];

  bool get isConnected => _connected;
  bool get isMuted => _muted;
  List<(String, String)> get transcript => List.unmodifiable(_transcript);

  Future<void> connect(RealtimeWebRtcTicket ticket) async {
    final pc = await createPeerConnection({'iceServers': []});
    _pc = pc;

    // Hardware echo cancellation + noise suppression + auto gain control.
    final stream = await navigator.mediaDevices.getUserMedia({
      'audio': {
        'echoCancellation': true,
        'noiseSuppression': true,
        'autoGainControl': true,
      },
      'video': false,
    });
    _localStream = stream;
    for (final track in stream.getAudioTracks()) {
      await pc.addTrack(track, stream);
    }

    final dc = await pc.createDataChannel('oai-events', RTCDataChannelInit());
    _eventsChannel = dc;
    dc.onMessage = (msg) {
      if (!msg.isBinary && msg.text.isNotEmpty) {
        unawaited(_handleServerEvent(msg.text));
      }
    };

    final offer = await pc.createOffer();
    await pc.setLocalDescription(offer);

    final sdpResp = await _http.post(
      Uri.parse(ticket.realtimeUrl),
      headers: {
        'Authorization': 'Bearer ${ticket.clientSecret}',
        'Content-Type': 'application/sdp',
      },
      body: offer.sdp,
    );

    if (sdpResp.statusCode < 200 || sdpResp.statusCode >= 300) {
      throw StateError('WebRTC SDP exchange failed (${sdpResp.statusCode}): ${sdpResp.body}');
    }

    await pc.setRemoteDescription(RTCSessionDescription(sdpResp.body, 'answer'));
    _connected = true;
    _muted = false;
    notifyListeners();
  }

  Future<void> _handleServerEvent(String rawJson) async {
    final ev = jsonDecode(rawJson) as Map<String, dynamic>;
    final type = ev['type'] as String?;

    if (type == 'conversation.item.input_audio_transcription.completed') {
      final text = (ev['transcript'] as String? ?? '').trim();
      if (text.isNotEmpty) {
        _transcript.add(('You', text));
        notifyListeners();
      }
      return;
    }

    if (type == 'response.audio_transcript.done') {
      final text = (ev['transcript'] as String? ?? '').trim();
      if (text.isNotEmpty) {
        _transcript.add(('Ino', text));
        notifyListeners();
      }
      return;
    }

    if (type == 'response.function_call_arguments.done' && ev['name'] == 'run_brain_turn') {
      final callId = ev['call_id'] as String? ?? '';
      final args = jsonDecode(ev['arguments'] as String? ?? '{}') as Map<String, dynamic>;
      final request = args['request'] as String? ?? '';
      final output = onBrainTurn != null ? await onBrainTurn!(request) : '{"ok":true}';

      _sendEvent({
        'type': 'conversation.item.create',
        'item': {
          'type': 'function_call_output',
          'call_id': callId,
          'output': output,
        },
      });
      _sendEvent({'type': 'response.create'});
    }
  }

  void _sendEvent(Map<String, dynamic> event) {
    _eventsChannel?.send(RTCDataChannelMessage(jsonEncode(event)));
  }

  void toggleMute() {
    _muted = !_muted;
    for (final track in _localStream?.getAudioTracks() ?? const <MediaStreamTrack>[]) {
      track.enabled = !_muted;
    }
    notifyListeners();
  }

  Future<void> disconnect() async {
    await _eventsChannel?.close();
    _eventsChannel = null;
    await _localStream?.dispose();
    _localStream = null;
    await _pc?.close();
    _pc = null;
    _connected = false;
    notifyListeners();
  }

  @override
  void dispose() {
    unawaited(disconnect());
    super.dispose();
  }
}
