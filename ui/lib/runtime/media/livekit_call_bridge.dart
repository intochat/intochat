import 'dart:async';
import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:livekit_client/livekit_client.dart';

typedef LiveKitParticipantsChanged = void Function(List<String> names);
typedef LiveKitTranscriptReceived = void Function(String speaker, String text);
typedef LiveKitAgentPhaseChanged = void Function(String phase);
typedef LiveKitErrorOccurred = void Function(String message);

@immutable
final class CallVideoTrackInfo {
  const CallVideoTrackInfo({
    required this.participantKey,
    required this.participantName,
    required this.track,
    required this.isLocal,
    required this.isScreenShare,
  });

  final String participantKey;
  final String participantName;
  final VideoTrack track;
  final bool isLocal;
  final bool isScreenShare;
}

class LiveKitCallBridge {
  Room? _room;
  EventsListener<RoomEvent>? _listener;
  final ValueNotifier<List<CallVideoTrackInfo>> _videoTracks =
      ValueNotifier<List<CallVideoTrackInfo>>(const []);

  bool get isConnected => _room?.connectionState == ConnectionState.connected;

  ValueListenable<List<CallVideoTrackInfo>> get videoTracks => _videoTracks;

  List<VideoTrack> get activeVideoTracks => [
    for (final info in _collectVideoTracks()) info.track,
  ];

  List<CallVideoTrackInfo> _collectVideoTracks() {
    final room = _room;
    if (room == null) return const [];
    final tracks = <CallVideoTrackInfo>[];
    final local = room.localParticipant;
    if (local != null) {
      for (final pub in local.videoTrackPublications) {
        if (pub.track is VideoTrack && !pub.muted) {
          final isScreen = pub.source == TrackSource.screenShareVideo;
          tracks.add(
            CallVideoTrackInfo(
              participantKey: 'you',
              participantName: 'You',
              track: pub.track! as VideoTrack,
              isLocal: true,
              isScreenShare: isScreen,
            ),
          );
        }
      }
    }
    for (final p in room.remoteParticipants.values) {
      final name = p.name.trim().isNotEmpty ? p.name.trim() : p.identity;
      for (final pub in p.videoTrackPublications) {
        if (pub.track is VideoTrack && pub.subscribed && !pub.muted) {
          final isScreen = pub.source == TrackSource.screenShareVideo;
          tracks.add(
            CallVideoTrackInfo(
              participantKey: name,
              participantName: name,
              track: pub.track! as VideoTrack,
              isLocal: false,
              isScreenShare: isScreen,
            ),
          );
        }
      }
    }
    return tracks;
  }

  void _emitVideoTracks() {
    _videoTracks.value = List<CallVideoTrackInfo>.unmodifiable(
      _collectVideoTracks(),
    );
  }

  Future<List<String>> enumerateAudioOutputs() async {
    try {
      final devices = await Hardware.instance.enumerateDevices();
      final outputs = [
        for (final d in devices)
          if (d.kind == 'audiooutput' && d.label.trim().isNotEmpty)
            d.label.trim(),
      ];
      return outputs.isEmpty ? const ['System Default'] : outputs;
    } catch (_) {
      return const ['System Default'];
    }
  }

  Future<MediaDevice?> _findAudioDevice(String kind, String deviceLabel) async {
    final target = deviceLabel.trim().toLowerCase();
    final devices = await Hardware.instance.enumerateDevices();
    final matchingKind = [
      for (final d in devices)
        if (d.kind == kind) d,
    ];
    if (matchingKind.isEmpty) return null;
    if (target.isEmpty || target == 'system default') {
      for (final d in matchingKind) {
        if (d.deviceId.toLowerCase() == 'default') return d;
      }
      return matchingKind.first;
    }
    for (final d in matchingKind) {
      if (d.label.trim().toLowerCase() == target) return d;
    }
    return null;
  }

  Future<void> setAudioInputDevice(String deviceLabel) async {
    final device = await _findAudioDevice('audioinput', deviceLabel);
    if (device == null) {
      throw StateError('Microphone "$deviceLabel" is unavailable.');
    }
    final room = _room;
    if (room != null) {
      await room.setAudioInputDevice(device);
    } else {
      await Hardware.instance.selectAudioInput(device);
    }
  }

  Future<void> setAudioOutputDevice(String deviceLabel) async {
    final device = await _findAudioDevice('audiooutput', deviceLabel);
    if (device == null) {
      throw StateError('Speaker "$deviceLabel" is unavailable.');
    }
    final room = _room;
    if (room != null) {
      await room.setAudioOutputDevice(device);
    } else {
      await Hardware.instance.selectAudioOutput(device);
    }
  }

  Future<void> connect({
    required String serverUrl,
    required String token,
    required bool enableVideo,
    required LiveKitParticipantsChanged onParticipants,
    required LiveKitTranscriptReceived onTranscript,
    required LiveKitAgentPhaseChanged onAgentPhase,
    required LiveKitErrorOccurred onError,
  }) async {
    await disconnect();
    final room = Room();
    _room = room;
    final listener = room.createListener();
    _listener = listener;

    void emitParticipants() {
      final names = [
        for (final p in room.remoteParticipants.values)
          if (!p.identity.toLowerCase().startsWith('agent-'))
            (p.name.trim().isNotEmpty ? p.name.trim() : p.identity),
      ];
      onParticipants(names);
    }

    listener
      ..on<ParticipantConnectedEvent>((_) {
        emitParticipants();
        _emitVideoTracks();
      })
      ..on<ParticipantDisconnectedEvent>((_) {
        emitParticipants();
        _emitVideoTracks();
      })
      ..on<LocalTrackPublishedEvent>((_) => _emitVideoTracks())
      ..on<LocalTrackUnpublishedEvent>((_) => _emitVideoTracks())
      ..on<TrackSubscribedEvent>((_) => _emitVideoTracks())
      ..on<TrackUnsubscribedEvent>((_) => _emitVideoTracks())
      ..on<TrackMutedEvent>((_) => _emitVideoTracks())
      ..on<TrackUnmutedEvent>((_) => _emitVideoTracks())
      ..on<DataReceivedEvent>((ev) {
        try {
          final text = utf8.decode(ev.data);
          final decoded = jsonDecode(text);
          if (decoded is! Map) return;
          final type = decoded['type']?.toString().toLowerCase() ?? '';
          if (type == 'state' && decoded['state'] != null) {
            onAgentPhase(decoded['state'].toString());
          } else if (type == 'error' && decoded['message'] != null) {
            onError(decoded['message'].toString());
          }
        } catch (_) {}
      })
      ..on<TranscriptionEvent>((ev) {
        final speaker = ev.participant.name.trim().isNotEmpty
            ? ev.participant.name.trim()
            : ev.participant.identity;
        for (final seg in ev.segments) {
          if (seg.isFinal && seg.text.trim().isNotEmpty) {
            onTranscript(speaker, seg.text.trim());
          }
        }
      });

    await room.connect(serverUrl, token);
    await room.localParticipant?.setMicrophoneEnabled(true);
    if (enableVideo) {
      await room.localParticipant?.setCameraEnabled(true);
    }
    emitParticipants();
    _emitVideoTracks();
  }

  Future<void> setMicEnabled(bool enabled) async {
    try {
      await _room?.localParticipant?.setMicrophoneEnabled(enabled);
    } catch (_) {}
  }

  Future<void> setCameraEnabled(bool enabled) async {
    try {
      await _room?.localParticipant?.setCameraEnabled(enabled);
      _emitVideoTracks();
    } catch (_) {}
  }

  Future<void> setScreenShareEnabled(bool enabled) async {
    try {
      await _room?.localParticipant?.setScreenShareEnabled(enabled);
      _emitVideoTracks();
    } catch (_) {}
  }

  Future<void> sendInterrupt() async {
    try {
      final payload = utf8.encode(jsonEncode({'type': 'interrupt'}));
      await _room?.localParticipant?.publishData(
        payload,
        reliable: true,
        topic: 'ino.call.control',
      );
    } catch (_) {}
  }

  Future<void> disconnect() async {
    await _listener?.dispose();
    _listener = null;
    final room = _room;
    _room = null;
    _videoTracks.value = const [];
    if (room != null) {
      try {
        await room.disconnect();
      } catch (_) {}
      try {
        await room.dispose();
      } catch (_) {}
    }
  }

  Future<void> dispose() async {
    await disconnect();
    _videoTracks.dispose();
  }
}
