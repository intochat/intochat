import 'dart:async';
import 'dart:convert';
import 'dart:io' show Platform;

import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:flutter/services.dart' show MethodChannel;
import 'package:livekit_client/livekit_client.dart';

typedef LiveKitParticipantsChanged = void Function(List<String> names);
typedef LiveKitTranscriptReceived = void Function(String speaker, String text);
typedef LiveKitAgentPhaseChanged = void Function(String phase);
typedef LiveKitErrorOccurred = void Function(String message);

final class LiveKitCallBridge {
  Room? _room;
  EventsListener<RoomEvent>? _listener;

  bool get isConnected => _room?.connectionState == ConnectionState.connected;

  List<VideoTrack> get activeVideoTracks {
    final room = _room;
    if (room == null) return const [];
    final tracks = <VideoTrack>[];
    final local = room.localParticipant;
    if (local != null) {
      for (final pub in local.videoTrackPublications) {
        if (pub.track is VideoTrack && !pub.muted) {
          tracks.add(pub.track! as VideoTrack);
        }
      }
    }
    for (final p in room.remoteParticipants.values) {
      for (final pub in p.videoTrackPublications) {
        if (pub.track is VideoTrack && pub.subscribed && !pub.muted) {
          tracks.add(pub.track! as VideoTrack);
        }
      }
    }
    return tracks;
  }

  static const MethodChannel _hostShellChannel = MethodChannel(
    'intochat.os/host_shell',
  );

  static Future<Map<String, List<String>>?> readMacOsNativeDevices() async {
    if (kIsWeb || !Platform.isMacOS) return null;
    final raw = await _hostShellChannel.invokeMapMethod<String, dynamic>(
      'listMediaDevices',
    );
    if (raw == null) return null;
    List<String> asList(String key) {
      final v = raw[key];
      if (v is! List) return const ['System Default'];
      final list = [
        for (final item in v)
          if (item != null && item.toString().trim().isNotEmpty)
            item.toString().trim(),
      ];
      return list.isEmpty ? const ['System Default'] : list;
    }

    return {
      'mics': asList('mics'),
      'speakers': asList('speakers'),
      'cameras': asList('cameras'),
    };
  }

  Future<({List<String> outputs, List<String> cameras})>
      enumerateAllDevices() async {
    try {
      final devices = await Hardware.instance.enumerateDevices();
      final outputs = [
        for (final d in devices)
          if (d.kind == 'audiooutput' && d.label.trim().isNotEmpty)
            d.label.trim(),
      ];
      final cameras = [
        for (final d in devices)
          if (d.kind == 'videoinput' && d.label.trim().isNotEmpty)
            d.label.trim(),
      ];
      return (
        outputs: outputs.isEmpty ? const ['System Default'] : outputs,
        cameras: cameras.isEmpty ? const ['System Default'] : cameras,
      );
    } catch (_) {
      return (
        outputs: const ['System Default'],
        cameras: const ['System Default'],
      );
    }
  }

  Future<List<String>> enumerateAudioOutputs() async =>
      (await enumerateAllDevices()).outputs;

  Future<List<String>> enumerateVideoInputs() async =>
      (await enumerateAllDevices()).cameras;

  Future<void> selectAudioInput(String? label) async {
    final target = await _findDevice('audioinput', label);
    if (target == null) return;
    try {
      if (_room != null) {
        await _room!.setAudioInputDevice(target);
      } else {
        await Hardware.instance.selectAudioInput(target);
      }
    } catch (_) {}
  }

  Future<void> selectAudioOutput(String? label) async {
    final target = await _findDevice('audiooutput', label);
    if (target == null) return;
    try {
      if (_room != null) {
        await _room!.setAudioOutputDevice(target);
      } else {
        await Hardware.instance.selectAudioOutput(target);
      }
    } catch (_) {}
  }

  Future<void> selectVideoInput(String? label) async {
    final target = await _findDevice('videoinput', label);
    if (target == null || _room == null) return;
    try {
      await _room!.setVideoInputDevice(target);
    } catch (_) {}
  }

  Future<MediaDevice?> _findDevice(String kind, String? label) async {
    if (label == null ||
        label.trim().isEmpty ||
        label.trim().toLowerCase() == 'system default') {
      return null;
    }
    try {
      final devices = await Hardware.instance.enumerateDevices();
      final needle = label.trim().toLowerCase();
      for (final d in devices) {
        if (d.kind == kind && d.label.trim().toLowerCase() == needle) {
          return d;
        }
      }
    } catch (_) {}
    return null;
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
      ..on<ParticipantConnectedEvent>((_) => emitParticipants())
      ..on<ParticipantDisconnectedEvent>((_) => emitParticipants())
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
  }

  Future<void> setMicEnabled(bool enabled) async {
    try {
      await _room?.localParticipant?.setMicrophoneEnabled(enabled);
    } catch (_) {}
  }

  Future<void> setCameraEnabled(bool enabled) async {
    try {
      await _room?.localParticipant?.setCameraEnabled(enabled);
    } catch (_) {}
  }

  Future<void> setScreenShareEnabled(bool enabled) async {
    try {
      await _room?.localParticipant?.setScreenShareEnabled(enabled);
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
    if (room != null) {
      try {
        await room.disconnect();
      } catch (_) {}
      try {
        await room.dispose();
      } catch (_) {}
    }
  }
}
