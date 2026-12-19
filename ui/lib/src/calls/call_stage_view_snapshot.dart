part of 'call_stage_view.dart';

extension _CallStageViewSnapshot on _CallStageViewState {
  String _renderSnapshot() {
    final session = _session;
    final talkSession = session is TalkCallSessionController ? session : null;
    final caps = session.capabilities;
    final connectedAt = session.connectedAt;
    return [
      session.callTitle,
      session.roomId,
      session.isConnected,
      session.isConnecting,
      session.isReconnecting,
      connectedAt?.microsecondsSinceEpoch,
      session.isMicEnabled,
      session.isSpeakerMuted,
      session.isCameraEnabled,
      talkSession?.isScreenSharing,
      talkSession?.screenShareSourceName,
      session.canPlaybackAudio,
      session.includeIno,
      session.agentDispatchError,
      session.inoError,
      session.isInoConnected,
      session.inoState,
      session.inoPhase.name,
      session.pushToAskActive,
      session.canSummonIno,
      session.error,
      session.preferredSurfaceMode.name,
      session.hasAnyActiveVideo,
      session.localTrackPublishRevision,
      caps.canSelectMic,
      caps.canSelectSpeaker,
      caps.canSelectCamera,
      caps.canToggleVideo,
      caps.canInvite,
      caps.canPushToAsk,
      caps.canInterrupt,
      caps.canAnswer,
      _wantsIno,
      _participantsSnapshot(),
      _transcriptSnapshot(),
      _deviceSnapshot(),
    ].join('\u0001');
  }

  String _participantsSnapshot() {
    final seen = <String>{};
    final parts = <String>[];
    void add(Participant? participant) {
      if (participant == null) return;
      if (seen.add(participant.identity)) {
        parts.add(_participantSnapshot(participant));
      }
    }

    add(_session.localParticipant);
    for (final participant in _session.allParticipants) {
      add(participant);
    }
    for (final participant in _session.remoteParticipants) {
      add(participant);
    }
    return parts.join('|');
  }

  String _participantSnapshot(Participant participant) {
    var role = '';
    try {
      role = roleOf(participant).name;
    } on Object {
      role = '';
    }
    var name = '';
    try {
      name = participant.name;
    } on Object {
      name = '';
    }
    var speaking = '';
    try {
      speaking = participant.isSpeaking ? 'speaking' : 'quiet';
    } on Object {
      speaking = '';
    }
    var audio = '';
    try {
      audio = isParticipantAudioMuted(participant) ? 'muted' : 'live';
    } on Object {
      audio = '';
    }
    var video = '';
    try {
      final publications = participant.videoTrackPublications;
      final active = publications.where((pub) => !pub.muted).length;
      video = '${publications.length}:$active';
    } on Object {
      video = '';
    }
    return [
      participant.identity,
      role,
      name,
      speaking,
      audio,
      video,
    ].join('\u0002');
  }

  String _transcriptSnapshot() {
    final captions = _session.captions;
    final tools = _session.activeTools;
    final buffer = StringBuffer()
      ..write(captions.length)
      ..write(':')
      ..write(tools.length);
    for (final caption in captions) {
      buffer
        ..write('|')
        ..write(caption.turnId)
        ..write('\u0002')
        ..write(caption.speaker)
        ..write('\u0002')
        ..write(caption.isFinal)
        ..write('\u0002')
        ..write(caption.text);
    }
    for (final tool in tools) {
      buffer
        ..write('|')
        ..write(tool.callId)
        ..write('\u0002')
        ..write(tool.status)
        ..write('\u0002')
        ..write(tool.label);
    }
    return buffer.toString();
  }

  String _deviceSnapshot() {
    String ids(List<MediaDevice> devices) => devices
        .map((device) => '${device.deviceId}\u0002${device.label}')
        .join(',');
    return [
      _devices.lastError,
      _devices.supportsSpeakerSelection,
      ids(_devices.audioInputs),
      ids(_devices.audioOutputs),
      ids(_devices.videoInputs),
      _devices.selectedAudioInput?.deviceId,
      _devices.selectedAudioOutput?.deviceId,
      _devices.selectedVideoInput?.deviceId,
    ].join('\u0001');
  }
}
