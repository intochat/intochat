import 'package:flutter/foundation.dart';
import 'package:livekit_client/livekit_client.dart';

enum CallSurfaceMode { audioStage, videoStage, minimizedPip }

enum CallAgentPhase {
  connecting,
  waiting,
  listening,
  thinking,
  speaking,
  failed,
}

@immutable
final class CallCaptionEntry {
  const CallCaptionEntry({
    required this.turnId,
    required this.speaker,
    required this.text,
    required this.isFinal,
  });

  final String turnId;
  final String speaker;
  final String text;
  final bool isFinal;

  CallCaptionEntry copyWith({
    String? turnId,
    String? speaker,
    String? text,
    bool? isFinal,
  }) {
    return CallCaptionEntry(
      turnId: turnId ?? this.turnId,
      speaker: speaker ?? this.speaker,
      text: text ?? this.text,
      isFinal: isFinal ?? this.isFinal,
    );
  }
}

@immutable
final class CallToolActivity {
  const CallToolActivity({
    required this.callId,
    required this.name,
    required this.status,
    required this.label,
  });

  final String callId;
  final String name;
  final String status;
  final String label;

  CallToolActivity copyWith({
    String? callId,
    String? name,
    String? status,
    String? label,
  }) {
    return CallToolActivity(
      callId: callId ?? this.callId,
      name: name ?? this.name,
      status: status ?? this.status,
      label: label ?? this.label,
    );
  }
}

@immutable
final class CallDeviceCapabilities {
  const CallDeviceCapabilities({
    required this.canSelectMic,
    required this.canSelectSpeaker,
    required this.canSelectCamera,
    required this.canToggleVideo,
    required this.canInvite,
    this.canPushToAsk = false,
    this.canInterrupt = false,
    this.canAnswer = false,
  });

  final bool canSelectMic;
  final bool canSelectSpeaker;
  final bool canSelectCamera;
  final bool canToggleVideo;
  final bool canInvite;
  final bool canPushToAsk;
  final bool canInterrupt;

  final bool canAnswer;
}

abstract interface class CallSessionController implements Listenable {
  String get callTitle;
  String get conversationId;
  String? get roomId;
  bool get isDisposed;
  bool get isConnected;
  bool get isConnecting;
  bool get isReconnecting;
  DateTime? get connectedAt;
  Duration get elapsed;

  bool get isMicEnabled;
  bool get isSpeakerMuted;
  bool get isCameraEnabled;
  bool get canPlaybackAudio;
  double get localAudioLevel;
  double get remoteAudioLevel;

  bool get includeIno;
  bool get agentDispatched;
  String? get agentDispatchError;
  bool get isInoConnected;
  String? get inoState;
  CallAgentPhase get inoPhase;
  bool get pushToAskActive;
  String? get error;
  String? get inoError;

  List<CallCaptionEntry> get captions;
  List<CallToolActivity> get activeTools;
  CallDeviceCapabilities get capabilities;

  bool get canSummonIno;

  int get localTrackPublishRevision;

  Room? get liveKitRoom;
  LocalParticipant? get localParticipant;
  List<RemoteParticipant> get remoteParticipants;
  List<Participant> get allParticipants;

  bool get hasAnyActiveVideo;

  CallSurfaceMode get preferredSurfaceMode;

  Future<void> toggleMic();
  Future<void> toggleSpeakerMute();
  Future<void> toggleCamera();
  Future<void> enableAudioPlayback();
  Future<void> sendPushToAsk({bool active = true});
  Future<void> sendInterrupt();
  Future<void> summonIno();
  void clearError() {}
  Future<void> disconnect();
  void dispose();
}
