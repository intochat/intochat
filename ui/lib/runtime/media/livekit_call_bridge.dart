import 'dart:async';
import 'dart:convert';

import 'package:intochat_os_flutter_shell/runtime/media/audio_out.dart';
import 'package:livekit_client/livekit_client.dart';

typedef LiveKitParticipantsChanged = void Function(List<String> names);
typedef LiveKitTranscriptReceived = void Function(String speaker, String text);
typedef LiveKitAgentPhaseChanged = void Function(String phase);
typedef LiveKitErrorOccurred = void Function(String message);
typedef LiveKitAudioInterrupted = void Function(String reason);

class LiveKitCallBridge {
  Room? _room;
  EventsListener<RoomEvent>? _listener;
  bool _micExpectedEnabled = false;

  bool get isConnected => _room?.connectionState == ConnectionState.connected;

  Stream<void> get onDeviceChange {
    late final StreamController<void> controller;
    StreamSubscription<List<MediaDevice>>? innerSub;
    controller = StreamController<void>.broadcast(
      onListen: () {
        runZonedGuarded(() {
          innerSub ??= Hardware.instance.onDeviceChange.stream.listen((_) {
            if (!controller.isClosed) controller.add(null);
          }, onError: (_) {});
        }, (_, _) {});
      },
      onCancel: () {
        final sub = innerSub;
        innerSub = null;
        if (sub != null) unawaited(sub.cancel());
      },
    );
    return controller.stream;
  }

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

  Future<List<String>> enumerateAudioInputs() async {
    try {
      final devices = await Hardware.instance.enumerateDevices();
      final inputs = <String>['System Default'];
      final seen = <String>{'system default'};
      for (final d in devices) {
        final label = d.label.trim();
        if (d.kind == 'audioinput' &&
            label.isNotEmpty &&
            seen.add(label.toLowerCase())) {
          inputs.add(label);
        }
      }
      return inputs;
    } catch (_) {
      return const ['System Default'];
    }
  }

  Future<List<String>> enumerateAudioOutputs() async {
    try {
      final devices = await Hardware.instance.enumerateDevices();
      final outputs = <String>['System Default'];
      final seen = <String>{'system default'};
      for (final d in devices) {
        final label = d.label.trim();
        if (d.kind == 'audiooutput' &&
            label.isNotEmpty &&
            seen.add(label.toLowerCase())) {
          outputs.add(label);
        }
      }
      return outputs;
    } catch (_) {
      return const ['System Default'];
    }
  }

  Future<MediaDevice?> _findDevice(String kind, String? label) async {
    final target = label?.trim() ?? '';
    try {
      final devices = await Hardware.instance.enumerateDevices();
      final matchingKind = [
        for (final d in devices)
          if (d.kind == kind) d,
      ];
      if (matchingKind.isEmpty) return null;
      if (target.isEmpty || target.toLowerCase() == 'system default') {
        for (final d in matchingKind) {
          if (d.deviceId == 'default' ||
              d.label.trim().toLowerCase().startsWith('default')) {
            return d;
          }
        }
        return matchingKind.first;
      }
      for (final d in matchingKind) {
        if (d.label.trim().toLowerCase() == target.toLowerCase()) {
          return d;
        }
      }
      return null;
    } catch (_) {
      return null;
    }
  }

  Future<void> connect({
    required String serverUrl,
    required String token,
    required bool enableVideo,
    String? selectedMic,
    String? selectedSpeaker,
    bool startMuted = false,
    required LiveKitParticipantsChanged onParticipants,
    required LiveKitTranscriptReceived onTranscript,
    required LiveKitAgentPhaseChanged onAgentPhase,
    required LiveKitErrorOccurred onError,
    LiveKitAudioInterrupted? onAudioInterrupted,
  }) async {
    await disconnect();
    final micDevice = await _findDevice('audioinput', selectedMic);
    final speakerDevice = await _findDevice('audiooutput', selectedSpeaker);
    final room = Room(
      roomOptions: RoomOptions(
        defaultAudioCaptureOptions: AudioCaptureOptions(
          deviceId: micDevice?.deviceId,
        ),
        defaultAudioOutputOptions: AudioOutputOptions(
          deviceId: speakerDevice?.deviceId,
        ),
      ),
    );
    _room = room;
    _micExpectedEnabled = !startMuted;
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
      ..on<LocalTrackUnpublishedEvent>((ev) {
        if (_micExpectedEnabled &&
            ev.publication.source == TrackSource.microphone) {
          onAudioInterrupted?.call('Microphone track was interrupted.');
        }
      })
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
    await room.localParticipant?.setMicrophoneEnabled(
      !startMuted,
      audioCaptureOptions: AudioCaptureOptions(deviceId: micDevice?.deviceId),
    );
    if (speakerDevice != null) {
      try {
        await room.setAudioOutputDevice(speakerDevice);
      } catch (_) {}
    }
    if (enableVideo) {
      await room.localParticipant?.setCameraEnabled(true);
    }
    emitParticipants();
  }

  Future<bool> selectAudioInput(String? deviceLabel) async {
    final device = await _findDevice('audioinput', deviceLabel);
    if (device == null) return false;
    try {
      final room = _room;
      if (room != null && isConnected) {
        await room.setAudioInputDevice(device);
      } else {
        await Hardware.instance.selectAudioInput(device);
      }
      return true;
    } catch (_) {
      return false;
    }
  }

  Future<AudioOutputRouteResult> selectAudioOutput(String? deviceLabel) async {
    final normalized = (deviceLabel == null || deviceLabel.trim().isEmpty)
        ? 'System Default'
        : deviceLabel.trim();
    final device = await _findDevice('audiooutput', normalized);
    if (device == null) {
      if (normalized.toLowerCase() == 'system default') {
        return const AudioOutputRouteResult.ok();
      }
      return AudioOutputRouteResult.unsupported(
        'Speaker "$normalized" is unavailable; using System Default.',
      );
    }
    try {
      final room = _room;
      if (room != null && isConnected) {
        await room.setAudioOutputDevice(device);
      } else {
        await Hardware.instance.selectAudioOutput(device);
      }
      return const AudioOutputRouteResult.ok();
    } catch (_) {
      return const AudioOutputRouteResult.unsupported(
        'Output device switching is restricted by this platform; using System Default.',
      );
    }
  }

  Future<void> setMicEnabled(bool enabled) async {
    _micExpectedEnabled = enabled;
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
    _micExpectedEnabled = false;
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
