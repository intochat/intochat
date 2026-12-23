import 'package:flutter/foundation.dart';

enum CallPhase { connecting, connected, reconnecting, ended, failed }

enum CallAgentPhase {
  connecting,
  waiting,
  listening,
  thinking,
  speaking,
  failed,
}

enum ParticipantRole { human, assistant, scribe }

@immutable
final class CallParticipant {
  const CallParticipant({
    required this.id,
    required this.name,
    required this.role,
    this.isLocal = false,
    this.isMuted = false,
    this.isSpeaking = false,
    this.videoTrack,
    this.screenTrack,
  });

  final String id;
  final String name;
  final ParticipantRole role;
  final bool isLocal;
  final bool isMuted;
  final bool isSpeaking;
  final Object? videoTrack;
  final Object? screenTrack;

  bool get hasVideo => videoTrack != null || screenTrack != null;
}

@immutable
final class CallCaption {
  const CallCaption({
    required this.turnId,
    required this.speaker,
    required this.text,
    required this.isFinal,
  });

  final String turnId;
  final String speaker;
  final String text;
  final bool isFinal;

  CallCaption copyWith({String? text, bool? isFinal}) => CallCaption(
    turnId: turnId,
    speaker: speaker,
    text: text ?? this.text,
    isFinal: isFinal ?? this.isFinal,
  );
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

  CallToolActivity copyWith({String? status, String? label}) =>
      CallToolActivity(
        callId: callId,
        name: name,
        status: status ?? this.status,
        label: label ?? this.label,
      );
}

@immutable
final class CallState {
  const CallState({
    this.callTitle = 'Call',
    this.conversationId = '',
    this.roomId,
    this.phase = CallPhase.connecting,
    this.connectedAt,
    this.participants = const [],
    this.captions = const [],
    this.activeTools = const [],
    this.micEnabled = true,
    this.speakerMuted = false,
    this.cameraEnabled = false,
    this.screenSharing = false,
    this.localAudioLevel = 0.0,
    this.remoteAudioLevel = 0.0,
    this.includeIno = false,
    this.agentPhase = CallAgentPhase.waiting,
    this.canSummonIno = false,
    this.canToggleVideo = true,
    this.canScreenShare = false,
    this.canInterrupt = true,
    this.error,
  });

  final String callTitle;
  final String conversationId;
  final String? roomId;
  final CallPhase phase;
  final DateTime? connectedAt;
  final List<CallParticipant> participants;
  final List<CallCaption> captions;
  final List<CallToolActivity> activeTools;
  final bool micEnabled;
  final bool speakerMuted;
  final bool cameraEnabled;
  final bool screenSharing;
  final double localAudioLevel;
  final double remoteAudioLevel;
  final bool includeIno;
  final CallAgentPhase agentPhase;
  final bool canSummonIno;
  final bool canToggleVideo;
  final bool canScreenShare;
  final bool canInterrupt;
  final String? error;

  bool get isConnecting => phase == CallPhase.connecting;
  bool get isConnected => phase == CallPhase.connected;
  bool get isReconnecting => phase == CallPhase.reconnecting;
  bool get hasAnyVideo => participants.any((p) => p.hasVideo);

  Duration get elapsed => connectedAt == null
      ? Duration.zero
      : DateTime.now().difference(connectedAt!);

  CallState copyWith({
    String? callTitle,
    String? conversationId,
    String? roomId,
    CallPhase? phase,
    DateTime? connectedAt,
    List<CallParticipant>? participants,
    List<CallCaption>? captions,
    List<CallToolActivity>? activeTools,
    bool? micEnabled,
    bool? speakerMuted,
    bool? cameraEnabled,
    bool? screenSharing,
    double? localAudioLevel,
    double? remoteAudioLevel,
    bool? includeIno,
    CallAgentPhase? agentPhase,
    bool? canSummonIno,
    bool? canToggleVideo,
    bool? canScreenShare,
    bool? canInterrupt,
    String? error,
    bool clearError = false,
  }) => CallState(
    callTitle: callTitle ?? this.callTitle,
    conversationId: conversationId ?? this.conversationId,
    roomId: roomId ?? this.roomId,
    phase: phase ?? this.phase,
    connectedAt: connectedAt ?? this.connectedAt,
    participants: participants ?? this.participants,
    captions: captions ?? this.captions,
    activeTools: activeTools ?? this.activeTools,
    micEnabled: micEnabled ?? this.micEnabled,
    speakerMuted: speakerMuted ?? this.speakerMuted,
    cameraEnabled: cameraEnabled ?? this.cameraEnabled,
    screenSharing: screenSharing ?? this.screenSharing,
    localAudioLevel: localAudioLevel ?? this.localAudioLevel,
    remoteAudioLevel: remoteAudioLevel ?? this.remoteAudioLevel,
    includeIno: includeIno ?? this.includeIno,
    agentPhase: agentPhase ?? this.agentPhase,
    canSummonIno: canSummonIno ?? this.canSummonIno,
    canToggleVideo: canToggleVideo ?? this.canToggleVideo,
    canScreenShare: canScreenShare ?? this.canScreenShare,
    canInterrupt: canInterrupt ?? this.canInterrupt,
    error: clearError ? null : (error ?? this.error),
  );
}
