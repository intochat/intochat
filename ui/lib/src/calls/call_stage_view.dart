import 'dart:async';
import 'dart:math' as math;

import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:livekit_client/livekit_client.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../core/friendly_error_banner.dart';
import '../core/friendly_error_formatter.dart';
import '../design/patterns/patterns.dart' show UiInoTile;
import '../theme/colors/ui_colors.dart';
import '../theme/mix/ui_theme.dart';
import '../theme/tokens/ui_tokens.dart';
import 'call_api.dart';
import 'domain/call_turn_model.dart';
import 'livekit_call_controller.dart';
import 'media_device_controller.dart';
import 'screen_collab_overlay.dart';
import 'screen_share_picker_dialog.dart';

/// Returns true when [participant] has no active unmuted audio publication.
///
/// LiveKit Agents workers can publish TTS audio under [TrackSource.unknown]
/// instead of [TrackSource.microphone], so checking `isMicrophoneEnabled()`
/// alone would erroneously flag a speaking agent as muted.
bool isParticipantAudioMuted(Participant participant) {
  if (participant.isMicrophoneEnabled()) return false;
  for (final pub in participant.audioTrackPublications) {
    if (!pub.muted && (pub.subscribed || participant is LocalParticipant)) {
      return false;
    }
  }
  return true;
}

/// Unified Warm Ink & Paper voice and video call stage (`DESIGN.md §13.5`).
///
/// Auto-switches cleanly between [_AudioOrbStage] (voice-reactive orb &
/// waveform when no video tracks are active) and [_VideoParticipantStage]
/// (1:1 PiP or multi-participant grid when local or remote video is active),
/// with live device pickers, toggleable transcript rail, tool chips, Ask Ino
/// group controls, and overflow-proof compact layout.
class CallStageView extends StatefulWidget {
  const CallStageView({
    super.key,
    required this.session,
    this.api,
    this.callTitle,
    this.includeIno,
    this.devices,
    this.onClose,
    this.onMinimize,
  });

  final CallSessionController session;
  final CallApi? api;
  final String? callTitle;
  final bool? includeIno;
  final MediaDeviceController? devices;
  final VoidCallback? onClose;
  final VoidCallback? onMinimize;

  @override
  State<CallStageView> createState() => _CallStageViewState();
}

enum _DeviceMenuKind { none, mic, speaker, camera }

class _CallStageViewState extends State<CallStageView> {
  late final MediaDeviceController _devices;
  late final bool _ownsDevices;
  Timer? _clockTimer;
  Duration _elapsed = Duration.zero;
  int _lastPublishRevision = 0;
  String? _lastRenderSnapshot;
  bool _copiedInvite = false;
  bool _showTranscript = false;
  String? _inviteError;
  _DeviceMenuKind _openMenu = _DeviceMenuKind.none;

  CallSessionController get _session => widget.session;

  String get _resolvedTitle {
    final explicit = widget.callTitle?.trim();
    if (explicit != null && explicit.isNotEmpty) return explicit;
    return _session.callTitle;
  }

  bool get _wantsIno => (widget.includeIno ?? false) || _session.includeIno;

  @override
  void initState() {
    super.initState();
    _ownsDevices = widget.devices == null;
    _devices =
        widget.devices ??
        MediaDeviceController(
          room: _session.liveKitRoom,
          listenDeviceChanges:
              _session.capabilities.canSelectMic ||
              _session.capabilities.canSelectSpeaker ||
              _session.capabilities.canSelectCamera,
        );
    _lastPublishRevision = _session.localTrackPublishRevision;
    _lastRenderSnapshot = _renderSnapshot();
    _session.addListener(_onChanged);
    _devices.addListener(_onChanged);
    if (_session.capabilities.canSelectMic ||
        _session.capabilities.canSelectSpeaker ||
        _session.capabilities.canSelectCamera) {
      unawaited(_devices.refreshDevices());
    }
    _clockTimer = Timer.periodic(const Duration(seconds: 1), (_) {
      if (_session.isConnected && mounted) {
        setState(() {
          if (_session.connectedAt == null) {
            _elapsed += const Duration(seconds: 1);
          }
        });
      }
    });
  }

  void _onChanged() {
    _devices.attachRoom(_session.liveKitRoom);
    final nextRev = _session.localTrackPublishRevision;
    if (nextRev != _lastPublishRevision) {
      _lastPublishRevision = nextRev;
      // On Web, browser device labels unlock only after getUserMedia succeeds;
      // refresh automatically as soon as a local track publishes.
      unawaited(_devices.refreshDevices());
    }
    if (!mounted) return;
    // Audio levels only reach the orb through its own [AnimatedBuilder]; every
    // other leaf is rebuilt from this snapshot, so a level-only notification
    // must not repaint the whole stage.
    final nextSnapshot = _renderSnapshot();
    if (nextSnapshot == _lastRenderSnapshot) return;
    _lastRenderSnapshot = nextSnapshot;
    setState(() {});
  }

  /// Primitive fingerprint of everything outside the audio-level leaves that
  /// [_CallStageViewState.build] reads. Cheap to compute on every notification;
  /// equality means the rendered tree would be identical.
  String _renderSnapshot() {
    final session = _session;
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

  Duration get _currentElapsed =>
      _session.connectedAt != null ? _session.elapsed : _elapsed;

  String _formatDuration(Duration d) {
    final m = d.inMinutes.remainder(60).toString().padLeft(2, '0');
    final s = d.inSeconds.remainder(60).toString().padLeft(2, '0');
    return d.inHours > 0 ? '${d.inHours}:$m:$s' : '$m:$s';
  }

  Future<void> _copyInviteLink() async {
    final api = widget.api;
    final roomId = _session.roomId;
    if (api == null || roomId == null || roomId.isEmpty) return;
    try {
      final hostBrain = _session is LiveKitCallController
          ? (_session as LiveKitCallController).hostBrain
          : null;
      final conversationHost = _session is LiveKitCallController
          ? (_session as LiveKitCallController).conversationHost
          : null;
      final invite = await api.createInvite(
        roomId: roomId,
        conversationId: _session.conversationId,
        hostBrain: hostBrain,
        conversationHost: conversationHost,
      );
      final fullUrl = api.baseUri.resolve(invite.joinPath).toString();
      await Clipboard.setData(ClipboardData(text: fullUrl));
      if (!mounted) return;
      setState(() {
        _copiedInvite = true;
        _inviteError = null;
      });
      Future<void>.delayed(const Duration(seconds: 2), () {
        if (mounted) setState(() => _copiedInvite = false);
      });
    } catch (e) {
      if (!mounted) return;
      setState(() => _inviteError = 'Invite failed: $e');
    }
  }

  void _toggleDeviceMenu(_DeviceMenuKind kind) {
    final next = _openMenu == kind ? _DeviceMenuKind.none : kind;
    setState(() => _openMenu = next);
    if (next != _DeviceMenuKind.none) {
      unawaited(_devices.refreshDevices());
    }
  }

  Future<void> _endCall() async {
    if (widget.onClose != null) {
      widget.onClose!();
    } else {
      await _session.disconnect();
      if (mounted) {
        await Navigator.of(context).maybePop();
      }
    }
  }

  @override
  void dispose() {
    _clockTimer?.cancel();
    _session.removeListener(_onChanged);
    _devices.removeListener(_onChanged);
    if (_ownsDevices) {
      _devices.dispose();
    }
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    // Call stage renders in Warm Ink dark studio mode (`DESIGN.md §13.5`)
    // via official `UiTheme.intochat(Brightness.dark)` tokens.
    return Theme(
      data: UiTheme.intochat(Brightness.dark),
      child: Builder(
        builder: (stageContext) {
          final c = UiColors.of(stageContext);
          final rawStatusError =
              _inviteError ?? _session.error ?? _devices.lastError;
          final statusError = rawStatusError == null
              ? null
              : FriendlyErrorFormatter.format(
                  rawStatusError,
                  action: _inviteError != null
                      ? 'create a call invite'
                      : 'connect to the call',
                );
          final dispatchError = _session.agentDispatchError?.trim();
          final hasDispatchError =
              dispatchError != null && dispatchError.isNotEmpty;
          final inoError = _session.inoError?.trim();
          final hasInoError = inoError != null && inoError.isNotEmpty;
          final warningText = hasDispatchError
              ? 'Ino failed to join: $dispatchError'
              : (hasInoError ? inoError : null);
          final hasInoBadgeState =
              _session.isInoConnected || _session.inoState != null;
          final isVideoStage =
              _session.preferredSurfaceMode == CallSurfaceMode.videoStage;
          final showInoBadge = hasInoBadgeState && isVideoStage;
          final showInoWaitingBanner =
              _wantsIno &&
              !hasInoBadgeState &&
              !hasDispatchError &&
              statusError == null;
          final captions = _session.captions;
          final activeTools = _session.activeTools;

          return CallbackShortcuts(
            bindings: {
              const SingleActivator(LogicalKeyboardKey.escape): () {
                if (_openMenu != _DeviceMenuKind.none) {
                  setState(() => _openMenu = _DeviceMenuKind.none);
                }
              },
            },
            child: Material(
              color: c.surfacePage,
              child: SafeArea(
                child: LayoutBuilder(
                  builder: (context, constraints) {
                    final wideForRail =
                        constraints.hasBoundedWidth &&
                        constraints.maxWidth >= 600;
                    final railWidth =
                        constraints.hasBoundedWidth &&
                            constraints.maxWidth >= 820
                        ? 300.0
                        : 230.0;
                    final compactHeight =
                        constraints.hasBoundedHeight &&
                        constraints.maxHeight <
                            (_showTranscript && !wideForRail ? 480 : 380);
                    final compactWidth =
                        constraints.hasBoundedWidth &&
                        constraints.maxWidth < 460;

                    final statusStrip =
                        (showInoBadge ||
                            showInoWaitingBanner ||
                            _session.isReconnecting ||
                            !_session.canPlaybackAudio ||
                            warningText != null)
                        ? Padding(
                            padding: const EdgeInsets.fromLTRB(16, 6, 16, 0),
                            child: Wrap(
                              spacing: 8,
                              runSpacing: 6,
                              alignment: WrapAlignment.center,
                              crossAxisAlignment: WrapCrossAlignment.center,
                              children: [
                                if (showInoBadge) _buildInoStateBadge(c),
                                if (showInoWaitingBanner)
                                  _buildInoWaitingBanner(c, failed: false),
                                if (_session.isReconnecting)
                                  _buildReconnectingPill(c),
                                if (!_session.canPlaybackAudio)
                                  _buildAudioUnlockButton(c),
                                if (warningText != null)
                                  _buildWarningPill(c, warningText),
                              ],
                            ),
                          )
                        : null;

                    final stageWidget = _buildPrimaryStage(c);
                    final stageArea = _showTranscript
                        ? (wideForRail
                              ? Row(
                                  crossAxisAlignment:
                                      CrossAxisAlignment.stretch,
                                  children: [
                                    Expanded(
                                      child: Padding(
                                        padding: const EdgeInsets.fromLTRB(
                                          16,
                                          12,
                                          12,
                                          10,
                                        ),
                                        child: stageWidget,
                                      ),
                                    ),
                                    SizedBox(
                                      width: railWidth,
                                      child: _TranscriptRail(
                                        captions: captions,
                                        tools: activeTools,
                                        onClose: () => setState(
                                          () => _showTranscript = false,
                                        ),
                                      ),
                                    ),
                                  ],
                                )
                              : Column(
                                  children: [
                                    Expanded(
                                      child: Padding(
                                        padding: const EdgeInsets.fromLTRB(
                                          16,
                                          10,
                                          16,
                                          8,
                                        ),
                                        child: stageWidget,
                                      ),
                                    ),
                                    SizedBox(
                                      height: 132,
                                      child: _TranscriptRail(
                                        captions: captions,
                                        tools: activeTools,
                                        compact: true,
                                        onClose: () => setState(
                                          () => _showTranscript = false,
                                        ),
                                      ),
                                    ),
                                  ],
                                ))
                        : Padding(
                            padding: const EdgeInsets.fromLTRB(16, 12, 16, 10),
                            child: stageWidget,
                          );

                    final body = compactHeight
                        ? SingleChildScrollView(
                            child: Column(
                              mainAxisSize: MainAxisSize.min,
                              children: [
                                _buildTopBar(c, compactWidth: compactWidth),
                                if (_session.isConnecting)
                                  LinearProgressIndicator(
                                    minHeight: 2,
                                    color: c.accent,
                                    backgroundColor: c.surfaceCard,
                                  ),
                                ?statusStrip,
                                if (statusError != null)
                                  FriendlyErrorBanner(
                                    key: const ValueKey(
                                      'video-call-error-banner',
                                    ),
                                    error: statusError,
                                    margin: const EdgeInsets.fromLTRB(
                                      20,
                                      8,
                                      20,
                                      0,
                                    ),
                                    detailsTitle: 'Call diagnostics',
                                    onDismiss: () {
                                      if (_inviteError != null) {
                                        setState(() => _inviteError = null);
                                      }
                                      _session.clearError();
                                      _devices.clearError();
                                    },
                                  ),
                                SizedBox(
                                  height: _showTranscript ? 260 : 156,
                                  child: stageArea,
                                ),
                                if (activeTools.any(
                                  (t) => t.status == 'running',
                                ))
                                  _buildLiveRunningToolIndicator(
                                    c,
                                    activeTools,
                                  ),
                                _buildCaptionBar(
                                  c,
                                  captions,
                                  reserveHeight: false,
                                ),
                                _buildControlDock(c),
                              ],
                            ),
                          )
                        : Column(
                            children: [
                              _buildTopBar(c, compactWidth: compactWidth),
                              if (_session.isConnecting)
                                LinearProgressIndicator(
                                  minHeight: 2,
                                  color: c.accent,
                                  backgroundColor: c.surfaceCard,
                                ),
                              ?statusStrip,
                              if (statusError != null)
                                FriendlyErrorBanner(
                                  key: const ValueKey(
                                    'video-call-error-banner',
                                  ),
                                  error: statusError,
                                  margin: const EdgeInsets.fromLTRB(
                                    20,
                                    8,
                                    20,
                                    0,
                                  ),
                                  detailsTitle: 'Call diagnostics',
                                  onDismiss: () {
                                    if (_inviteError != null) {
                                      setState(() => _inviteError = null);
                                    }
                                    _session.clearError();
                                    _devices.clearError();
                                  },
                                ),
                              Expanded(child: stageArea),
                              if (activeTools.any((t) => t.status == 'running'))
                                _buildLiveRunningToolIndicator(c, activeTools),
                              _buildCaptionBar(
                                c,
                                captions,
                                reserveHeight: !isVideoStage,
                              ),
                              _buildControlDock(c),
                            ],
                          );

                    return Stack(
                      children: [
                        body,
                        if (_openMenu != _DeviceMenuKind.none) ...[
                          Positioned.fill(
                            child: GestureDetector(
                              behavior: HitTestBehavior.translucent,
                              onTap: () => setState(
                                () => _openMenu = _DeviceMenuKind.none,
                              ),
                            ),
                          ),
                          Positioned(
                            left: 20,
                            right: 20,
                            bottom: 84,
                            child: Center(child: _buildInlineDevicePanel(c)),
                          ),
                        ],
                      ],
                    );
                  },
                ),
              ),
            ),
          );
        },
      ),
    );
  }

  Widget _buildPrimaryStage(UiColors c) {
    if (_session is LiveKitCallController) {
      final lk = _session as LiveKitCallController;
      final activeShare = lk.activeScreenShare;
      if (activeShare != null) {
        return AnimatedBuilder(
          animation: lk,
          builder: (context, _) => ScreenCollabStage(
            controller: lk,
            sharer: activeShare.$1,
            track: activeShare.$2,
          ),
        );
      }
    }
    if (_session.preferredSurfaceMode == CallSurfaceMode.videoStage) {
      return _buildVideoStage(
        c,
        _session.localParticipant,
        _session.remoteParticipants,
      );
    }
    // The orb's glow and waveform bars are the only leaves driven by
    // `localAudioLevel`/`remoteAudioLevel`, which notify several times per
    // second while anyone speaks. Listening here keeps those ticks out of the
    // rest of the stage; the enclosing state rebuild reconstructs this builder
    // for the slow-moving values (title, phase, elapsed).
    return AnimatedBuilder(
      animation: _session,
      builder: (context, _) => _AudioOrbStage(
        title: _resolvedTitle,
        includeIno: _wantsIno,
        phase: _session.inoPhase,
        isConnected: _session.isConnected,
        isConnecting: _session.isConnecting,
        audioLevel: math.max(
          _session.localAudioLevel,
          _session.remoteAudioLevel,
        ),
        elapsedMs: _currentElapsed.inMilliseconds,
        onInterrupt:
            (_session.inoPhase == CallAgentPhase.speaking &&
                _session.capabilities.canInterrupt)
            ? () => unawaited(_session.sendInterrupt())
            : null,
      ),
    );
  }

  Widget _buildInlineDevicePanel(UiColors c) {
    final (title, devices, selected, onSelect) = switch (_openMenu) {
      _DeviceMenuKind.mic => (
        'Microphone',
        _devices.audioInputs,
        _devices.selectedAudioInput,
        _devices.selectAudioInput,
      ),
      _DeviceMenuKind.speaker => (
        'Speaker',
        _devices.audioOutputs,
        _devices.selectedAudioOutput,
        _devices.selectAudioOutput,
      ),
      _DeviceMenuKind.camera => (
        'Camera',
        _devices.videoInputs,
        _devices.selectedVideoInput,
        _devices.selectVideoInput,
      ),
      _DeviceMenuKind.none => (
        '',
        const <MediaDevice>[],
        null,
        _devices.selectAudioInput,
      ),
    };

    final emptyLabel = (_openMenu == _DeviceMenuKind.speaker && kIsWeb)
        ? 'Using browser system default output'
        : 'No $title devices found';

    return ConstrainedBox(
      constraints: const BoxConstraints(maxWidth: 360, maxHeight: 280),
      child: Material(
        color: c.surfaceCard,
        elevation: 12,
        borderRadius: BorderRadius.circular(UiRadius.card),
        child: Container(
          decoration: BoxDecoration(
            borderRadius: BorderRadius.circular(UiRadius.card),
            border: Border.all(color: c.borderHairline),
          ),
          padding: const EdgeInsets.symmetric(vertical: 8),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Padding(
                padding: const EdgeInsets.fromLTRB(14, 4, 14, 8),
                child: Text(
                  title.toUpperCase(),
                  style: UiType.textStyle(
                    11.5,
                    weight: FontWeight.w700,
                    color: c.textMuted,
                    letterSpacing: 0.6,
                  ),
                ),
              ),
              if (devices.isEmpty)
                Padding(
                  padding: const EdgeInsets.fromLTRB(14, 4, 14, 10),
                  child: Text(
                    emptyLabel,
                    style: UiType.textStyle(13, color: c.textMuted),
                  ),
                )
              else
                Flexible(
                  child: ListView.builder(
                    shrinkWrap: true,
                    itemCount: devices.length,
                    itemBuilder: (ctx, index) {
                      final d = devices[index];
                      final isSelected = selected?.deviceId == d.deviceId;
                      return InkWell(
                        onTap: () {
                          unawaited(onSelect(d));
                          setState(() => _openMenu = _DeviceMenuKind.none);
                        },
                        child: Padding(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 14,
                            vertical: 10,
                          ),
                          child: Row(
                            children: [
                              Icon(
                                isSelected
                                    ? LucideIcons.check
                                    : LucideIcons.circle,
                                size: 14,
                                color: isSelected
                                    ? c.accent
                                    : UiColors.transparent,
                              ),
                              const SizedBox(width: 10),
                              Expanded(
                                child: Text(
                                  d.label.isNotEmpty
                                      ? d.label
                                      : (d.deviceId.isNotEmpty
                                            ? d.deviceId
                                            : '$title ${index + 1}'),
                                  overflow: TextOverflow.ellipsis,
                                  style: UiType.textStyle(
                                    13,
                                    color: c.textStrong,
                                    weight: isSelected
                                        ? FontWeight.w600
                                        : FontWeight.w400,
                                  ),
                                ),
                              ),
                            ],
                          ),
                        ),
                      );
                    },
                  ),
                ),
            ],
          ),
        ),
      ),
    );
  }

  Widget _buildTopBar(UiColors c, {required bool compactWidth}) {
    final count = _session.allParticipants.length;
    final statusLabel = _session.isConnected
        ? (count > 0
              ? '${_formatDuration(_currentElapsed)} · $count in call'
              : _formatDuration(_currentElapsed))
        : 'Connecting…';

    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 12, 16, 6),
      child: Row(
        children: [
          Expanded(
            child: Row(
              children: [
                Icon(
                  _session.isConnected
                      ? LucideIcons.radio
                      : LucideIcons.loaderCircle,
                  size: 15,
                  color: _session.isConnected ? c.done : c.working,
                ),
                const SizedBox(width: 8),
                Flexible(
                  flex: 2,
                  child: Text(
                    _resolvedTitle,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      15,
                      color: c.textStrong,
                      weight: FontWeight.w600,
                      letterSpacing: -0.2,
                    ),
                  ),
                ),
                const SizedBox(width: 8),
                Flexible(
                  child: Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 8,
                      vertical: 3,
                    ),
                    decoration: BoxDecoration(
                      color: c.surfaceSunk,
                      borderRadius: BorderRadius.circular(UiRadius.pill),
                      border: Border.all(color: c.borderHairline),
                    ),
                    child: Text(
                      statusLabel,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.tabularStyle(12, color: c.textMuted),
                    ),
                  ),
                ),
              ],
            ),
          ),
          const SizedBox(width: 8),
          _TopActionPill(
            key: const ValueKey('call-transcript-toggle'),
            icon: LucideIcons.captions,
            label: compactWidth ? null : 'Transcript',
            tooltip: _showTranscript ? 'Hide transcript' : 'Show transcript',
            accent: _showTranscript ? c.accent : null,
            onTap: () => setState(() => _showTranscript = !_showTranscript),
          ),
          if (_session.capabilities.canInvite && widget.api != null) ...[
            const SizedBox(width: 6),
            _TopActionPill(
              key: const ValueKey('call-copy-invite-link'),
              icon: _copiedInvite ? LucideIcons.check : LucideIcons.link,
              label: compactWidth
                  ? null
                  : (_copiedInvite ? 'Copied' : 'Copy Call Link'),
              tooltip: _copiedInvite
                  ? 'Call link copied'
                  : 'Copy shareable call link',
              accent: _copiedInvite ? c.done : null,
              onTap: _session.roomId != null ? _copyInviteLink : null,
            ),
          ],
          if (widget.onMinimize != null) ...[
            const SizedBox(width: 6),
            _TopActionPill(
              icon: LucideIcons.minimize2,
              label: 'Minimize',
              tooltip: 'Minimize call',
              onTap: widget.onMinimize,
            ),
          ],
        ],
      ),
    );
  }

  Widget _buildInoWaitingBanner(UiColors c, {required bool failed}) {
    final tone = failed ? c.error : c.working;
    final icon = failed ? LucideIcons.triangleAlert : LucideIcons.loaderCircle;
    final text = failed
        ? 'Ino failed to join this call.'
        : 'Waiting for Ino to join…';
    return ConstrainedBox(
      constraints: const BoxConstraints(maxWidth: 480),
      child: Container(
        key: const ValueKey('ino-waiting-banner'),
        padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 6),
        decoration: BoxDecoration(
          color: tone.withValues(alpha: 0.14),
          borderRadius: BorderRadius.circular(UiRadius.pill),
          border: Border.all(color: tone.withValues(alpha: 0.45)),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(icon, size: 13, color: tone),
            const SizedBox(width: 6),
            Flexible(
              child: Text(
                text,
                maxLines: 2,
                softWrap: true,
                overflow: TextOverflow.ellipsis,
                style: UiType.textStyle(
                  12,
                  color: c.textStrong,
                  weight: FontWeight.w500,
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }

  Widget _buildReconnectingPill(UiColors c) {
    return Container(
      key: const ValueKey('call-reconnecting-banner'),
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
      decoration: BoxDecoration(
        color: c.working.withValues(alpha: 0.16),
        borderRadius: BorderRadius.circular(UiRadius.pill),
        border: Border.all(color: c.working.withValues(alpha: 0.5)),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(LucideIcons.refreshCw, size: 13, color: c.working),
          const SizedBox(width: 6),
          Text(
            'Reconnecting…',
            style: UiType.textStyle(
              12,
              color: c.textStrong,
              weight: FontWeight.w600,
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildInoStateBadge(UiColors c) {
    final rawState = _session.inoState ?? 'listening';
    final (label, color, icon) = switch (rawState) {
      'thinking' => ('Ino · Thinking', c.working, LucideIcons.sparkles),
      'speaking' => ('Ino · Speaking', c.accent, LucideIcons.audioLines),
      _ => ('Ino · Listening', c.done, LucideIcons.ear),
    };
    return Container(
      key: const ValueKey('ino-state-badge'),
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
      decoration: BoxDecoration(
        color: color.withValues(alpha: 0.16),
        borderRadius: BorderRadius.circular(UiRadius.pill),
        border: Border.all(color: color.withValues(alpha: 0.5)),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(icon, size: 13, color: color),
          const SizedBox(width: 6),
          Text(
            label,
            style: UiType.textStyle(
              12,
              color: c.textStrong,
              weight: FontWeight.w600,
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildAudioUnlockButton(UiColors c) {
    return OutlinedButton.icon(
      key: const ValueKey('audio-unlock-cta'),
      style: OutlinedButton.styleFrom(
        foregroundColor: c.textStrong,
        backgroundColor: c.accent.withValues(alpha: 0.18),
        side: BorderSide(color: c.accent.withValues(alpha: 0.6)),
        padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 6),
        minimumSize: Size.zero,
        tapTargetSize: MaterialTapTargetSize.shrinkWrap,
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(UiRadius.pill),
        ),
      ),
      onPressed: () => unawaited(_session.enableAudioPlayback()),
      icon: Icon(LucideIcons.volume2, size: 14, color: c.accent),
      label: Text(
        'Enable Audio',
        style: UiType.textStyle(
          12,
          weight: FontWeight.w600,
          color: c.textStrong,
        ),
      ),
    );
  }

  Widget _buildWarningPill(UiColors c, String message) {
    return ConstrainedBox(
      constraints: const BoxConstraints(maxWidth: 560),
      child: Container(
        key: const ValueKey('ino-warning-pill'),
        padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 7),
        decoration: BoxDecoration(
          color: c.working.withValues(alpha: 0.14),
          borderRadius: BorderRadius.circular(UiRadius.input),
          border: Border.all(color: c.working.withValues(alpha: 0.45)),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Padding(
              padding: const EdgeInsets.only(top: 2),
              child: Icon(
                LucideIcons.triangleAlert,
                size: 13,
                color: c.working,
              ),
            ),
            const SizedBox(width: 8),
            Flexible(
              child: Text(
                message,
                maxLines: 4,
                softWrap: true,
                overflow: TextOverflow.ellipsis,
                style: UiType.textStyle(12, color: c.textStrong, height: 1.35),
              ),
            ),
          ],
        ),
      ),
    );
  }

  Widget _buildLiveRunningToolIndicator(
    UiColors c,
    List<CallToolActivity> tools,
  ) {
    final running = tools.lastWhere(
      (t) => t.status == 'running',
      orElse: () => tools.last,
    );
    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 0, 16, 6),
      child: Center(
        child: Container(
          key: const ValueKey('ino-tool-chips'),
          padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(UiRadius.pill),
            border: Border.all(color: c.accent.withValues(alpha: 0.45)),
          ),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(LucideIcons.loaderCircle, size: 12, color: c.accent),
              const SizedBox(width: 6),
              ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: 240),
                child: Text(
                  running.label,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    11.5,
                    color: c.textStrong,
                    weight: FontWeight.w500,
                  ),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }

  Widget _buildCaptionBar(
    UiColors c,
    List<CallCaptionEntry> captions, {
    required bool reserveHeight,
  }) {
    if (captions.isEmpty) {
      return reserveHeight
          ? const SizedBox(height: 52)
          : const SizedBox.shrink();
    }
    final latest = captions.last;
    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 0, 16, 8),
      child: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 560),
          child: Container(
            key: const ValueKey('live-caption-bar'),
            padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 8),
            decoration: BoxDecoration(
              color: c.surfaceCard.withValues(alpha: 0.72),
              borderRadius: BorderRadius.circular(UiRadius.card),
              border: Border.all(
                color: c.borderHairline.withValues(alpha: 0.7),
              ),
            ),
            child: RichText(
              textAlign: TextAlign.center,
              maxLines: 2,
              overflow: TextOverflow.ellipsis,
              text: TextSpan(
                children: [
                  TextSpan(
                    text: '${latest.speaker}  ',
                    style: UiType.textStyle(
                      12.5,
                      color: latest.speaker == 'You' ? c.textMuted : c.accent,
                      weight: FontWeight.w600,
                      height: 1.4,
                    ),
                  ),
                  TextSpan(
                    text: latest.text,
                    style: UiType.textStyle(
                      13,
                      color: latest.isFinal ? c.textStrong : c.textMuted,
                      height: 1.4,
                    ),
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }

  Widget _buildVideoStage(
    UiColors c,
    LocalParticipant? local,
    List<RemoteParticipant> remotes,
  ) {
    if (remotes.isEmpty && local == null) {
      return Center(
        key: const ValueKey('call-video-stage'),
        child: FittedBox(
          fit: BoxFit.scaleDown,
          child: Padding(
            padding: const EdgeInsets.all(8),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                Container(
                  width: 72,
                  height: 72,
                  decoration: BoxDecoration(
                    color: c.surfaceCard,
                    shape: BoxShape.circle,
                    border: Border.all(color: c.borderHairline),
                  ),
                  child: Icon(LucideIcons.video, color: c.accent, size: 30),
                ),
                const SizedBox(height: 14),
                Text(
                  _session.isConnecting
                      ? 'Joining call…'
                      : 'Waiting for others to join',
                  style: UiType.textStyle(14, color: c.textMuted),
                ),
              ],
            ),
          ),
        ),
      );
    }

    if (remotes.isEmpty && local != null) {
      return KeyedSubtree(
        key: const ValueKey('call-video-stage'),
        child: _ParticipantCard(participant: local, mirror: true),
      );
    }

    if (remotes.length == 1 && local != null) {
      return LayoutBuilder(
        key: const ValueKey('call-video-stage'),
        builder: (context, constraints) {
          final showPip =
              constraints.maxWidth >= 220 && constraints.maxHeight >= 110;
          final pipWidth = (constraints.maxWidth * 0.28).clamp(96.0, 200.0);
          final pipHeight = (constraints.maxHeight * 0.28).clamp(68.0, 136.0);
          return Stack(
            children: [
              Positioned.fill(
                child: _ParticipantCard(participant: remotes.first),
              ),
              if (showPip)
                Positioned(
                  right: 16,
                  bottom: 16,
                  width: pipWidth,
                  height: pipHeight,
                  child: _ParticipantCard(
                    participant: local,
                    mirror: true,
                    compact: true,
                  ),
                ),
            ],
          );
        },
      );
    }

    final participants = _session.allParticipants
        .where((p) => roleOf(p) == CallParticipantRole.human)
        .toList();
    final crossAxisCount = participants.length <= 4 ? 2 : 3;
    return GridView.builder(
      key: const ValueKey('call-video-stage'),
      gridDelegate: SliverGridDelegateWithFixedCrossAxisCount(
        crossAxisCount: crossAxisCount,
        crossAxisSpacing: 12,
        mainAxisSpacing: 12,
        childAspectRatio: 16 / 10,
      ),
      itemCount: participants.length,
      itemBuilder: (context, index) {
        final p = participants[index];
        return _ParticipantCard(participant: p, mirror: p is LocalParticipant);
      },
    );
  }

  Widget _buildControlDock(UiColors c) {
    final caps = _session.capabilities;
    final remoteHumanCount = _session.remoteParticipants
        .where((p) => roleOf(p) == CallParticipantRole.human)
        .length;
    final audience = resolveCallAudience(
      hasIno: _wantsIno || _session.isInoConnected,
      remoteHumanCount: remoteHumanCount,
    );
    final inoControl = resolveInoControl(
      audience: audience,
      isInoSpeaking: _session.inoPhase == CallAgentPhase.speaking,
      canAnswer: caps.canAnswer,
      canInterrupt: caps.canInterrupt,
      canPushToAsk: caps.canPushToAsk,
      pushToAskActive: _session.pushToAskActive,
      canSummonIno: _session.canSummonIno,
    );
    final showInterruptIno = inoControl is InterruptInoControl;
    final showAskIno = inoControl is PushToAskInoControl;
    final showSummonIno = inoControl is SummonInoControl;
    final canSelectSpeaker =
        caps.canSelectSpeaker && _devices.supportsSpeakerSelection;

    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 4, 16, 16),
      child: Center(
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(UiRadius.panel),
            border: Border.all(color: c.borderHairline),
          ),
          child: Wrap(
            spacing: 10,
            runSpacing: 8,
            alignment: WrapAlignment.center,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              if (caps.canSelectMic)
                _SplitDeviceControl(
                  key: const ValueKey('call-mic-control'),
                  icon: _session.isMicEnabled
                      ? LucideIcons.mic
                      : LucideIcons.micOff,
                  label: _session.isMicEnabled ? 'Mic' : 'Muted',
                  active: _session.isMicEnabled,
                  menuOpen: _openMenu == _DeviceMenuKind.mic,
                  onToggle: _session.isConnected ? _session.toggleMic : null,
                  onOpenMenu: () => _toggleDeviceMenu(_DeviceMenuKind.mic),
                  menuTooltip: 'Switch Microphone',
                )
              else
                _ToggleControlPill(
                  key: const ValueKey('call-mic-control'),
                  icon: _session.isMicEnabled
                      ? LucideIcons.mic
                      : LucideIcons.micOff,
                  label: _session.isMicEnabled ? 'Mic' : 'Muted',
                  active: _session.isMicEnabled,
                  onTap: _session.toggleMic,
                ),
              if (canSelectSpeaker)
                _SplitDeviceControl(
                  key: const ValueKey('call-speaker-control'),
                  icon: _session.isSpeakerMuted
                      ? LucideIcons.volumeX
                      : LucideIcons.volume2,
                  label: _session.isSpeakerMuted ? 'Spkr Off' : 'Speaker',
                  active: !_session.isSpeakerMuted,
                  menuOpen: _openMenu == _DeviceMenuKind.speaker,
                  onToggle: _session.toggleSpeakerMute,
                  onOpenMenu: () => _toggleDeviceMenu(_DeviceMenuKind.speaker),
                  menuTooltip: 'Switch Speaker',
                )
              else
                _ToggleControlPill(
                  key: const ValueKey('call-speaker-control'),
                  icon: _session.isSpeakerMuted
                      ? LucideIcons.volumeX
                      : LucideIcons.volume2,
                  label: _session.isSpeakerMuted ? 'Spkr Off' : 'Speaker',
                  active: !_session.isSpeakerMuted,
                  tooltip: (kIsWeb && caps.canSelectSpeaker)
                      ? 'System default speaker (browser controlled)'
                      : 'Mute speaker',
                  onTap: _session.toggleSpeakerMute,
                ),
              if (caps.canToggleVideo)
                _SplitDeviceControl(
                  key: const ValueKey('call-camera-control'),
                  icon: _session.isCameraEnabled
                      ? LucideIcons.video
                      : LucideIcons.videoOff,
                  label: _session.isCameraEnabled ? 'Camera' : 'Cam Off',
                  active: _session.isCameraEnabled,
                  alertWhenInactive: false,
                  menuOpen: _openMenu == _DeviceMenuKind.camera,
                  onToggle: _session.isConnected ? _session.toggleCamera : null,
                  onOpenMenu: () => _toggleDeviceMenu(_DeviceMenuKind.camera),
                  menuTooltip: 'Switch Camera',
                ),
              if (_session is LiveKitCallController && _session.isConnected)
                Builder(
                  builder: (context) {
                    final lk = _session as LiveKitCallController;
                    final sharing = lk.isScreenSharing;
                    return _ToggleControlPill(
                      key: const ValueKey('call-screen-share-control'),
                      icon: sharing
                          ? LucideIcons.monitorOff
                          : LucideIcons.monitorUp,
                      label: sharing ? 'Stop Share' : 'Share',
                      active: sharing,
                      tooltip: sharing
                          ? 'Stop sharing screen'
                          : 'Share screen or window (with audio)',
                      onTap: () async {
                        if (sharing) {
                          await lk.stopScreenShare();
                          return;
                        }
                        if (kIsWeb) {
                          await lk.startScreenShare(captureAudio: true);
                          return;
                        }
                        final sel = await ScreenSharePickerDialog.show(context);
                        if (sel != null) {
                          await lk.startScreenShare(
                            sourceId: sel.sourceId,
                            sourceName: sel.sourceName,
                            captureAudio: sel.captureAudio,
                            mediaMode: sel.mediaMode,
                          );
                        }
                      },
                    );
                  },
                ),
              if (showInterruptIno)
                OutlinedButton.icon(
                  key: const ValueKey('interrupt-ino-button'),
                  style: OutlinedButton.styleFrom(
                    foregroundColor: c.textStrong,
                    backgroundColor: c.accent.withValues(alpha: 0.2),
                    side: BorderSide(color: c.accent),
                    padding: const EdgeInsets.symmetric(
                      horizontal: 12,
                      vertical: 10,
                    ),
                    shape: RoundedRectangleBorder(
                      borderRadius: BorderRadius.circular(UiRadius.card),
                    ),
                  ),
                  onPressed: () => unawaited(_session.sendInterrupt()),
                  icon: Icon(LucideIcons.square, size: 14, color: c.accent),
                  label: Text(
                    'Interrupt',
                    style: UiType.textStyle(
                      13,
                      weight: FontWeight.w600,
                      color: c.textStrong,
                    ),
                  ),
                ),
              if (showAskIno)
                OutlinedButton.icon(
                  key: const ValueKey('ask-ino-button'),
                  style: OutlinedButton.styleFrom(
                    foregroundColor: c.textStrong,
                    backgroundColor: _session.pushToAskActive
                        ? c.accent.withValues(alpha: 0.25)
                        : c.surfaceSunk,
                    side: BorderSide(
                      color: _session.pushToAskActive
                          ? c.accent
                          : c.borderHairline,
                    ),
                    padding: const EdgeInsets.symmetric(
                      horizontal: 12,
                      vertical: 10,
                    ),
                    shape: RoundedRectangleBorder(
                      borderRadius: BorderRadius.circular(UiRadius.card),
                    ),
                  ),
                  onPressed: () => unawaited(
                    _session.sendPushToAsk(active: !_session.pushToAskActive),
                  ),
                  icon: Icon(LucideIcons.sparkles, size: 15, color: c.accent),
                  label: Text(
                    _session.pushToAskActive ? 'Asking Ino' : 'Ask Ino',
                    style: UiType.textStyle(
                      13,
                      weight: FontWeight.w500,
                      color: c.textStrong,
                    ),
                  ),
                ),
              if (showSummonIno)
                OutlinedButton.icon(
                  key: const ValueKey('invite-ino-button'),
                  style: OutlinedButton.styleFrom(
                    foregroundColor: c.textStrong,
                    backgroundColor: c.surfaceSunk,
                    side: BorderSide(color: c.borderHairline),
                    padding: const EdgeInsets.symmetric(
                      horizontal: 12,
                      vertical: 10,
                    ),
                    shape: RoundedRectangleBorder(
                      borderRadius: BorderRadius.circular(UiRadius.card),
                    ),
                  ),
                  onPressed: () => unawaited(_session.summonIno()),
                  icon: Icon(LucideIcons.sparkles, size: 15, color: c.accent),
                  label: Text(
                    'Invite Ino',
                    style: UiType.textStyle(
                      13,
                      weight: FontWeight.w500,
                      color: c.textStrong,
                    ),
                  ),
                ),
              FilledButton.icon(
                style: FilledButton.styleFrom(
                  backgroundColor: c.error,
                  foregroundColor: c.onAccent,
                  padding: const EdgeInsets.symmetric(
                    horizontal: 16,
                    vertical: 12,
                  ),
                  shape: RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(UiRadius.card),
                  ),
                ),
                onPressed: _endCall,
                icon: const Icon(LucideIcons.phoneOff, size: 16),
                label: Text(
                  'Leave',
                  style: UiType.textStyle(
                    13,
                    weight: FontWeight.w600,
                    color: c.onAccent,
                  ),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

class _AudioOrbStage extends StatelessWidget {
  const _AudioOrbStage({
    required this.title,
    required this.includeIno,
    required this.phase,
    required this.isConnected,
    required this.isConnecting,
    required this.audioLevel,
    required this.elapsedMs,
    this.onInterrupt,
  });

  final String title;
  final bool includeIno;
  final CallAgentPhase phase;
  final bool isConnected;
  final bool isConnecting;
  final double audioLevel;
  final int elapsedMs;
  final VoidCallback? onInterrupt;

  String get _phaseCaption {
    if (isConnecting) return 'Connecting…';
    if (!includeIno) {
      return isConnected
          ? 'Voice call connected'
          : 'Waiting for others to join';
    }
    return switch (phase) {
      CallAgentPhase.connecting => 'Connecting…',
      CallAgentPhase.waiting => 'Waiting for Ino…',
      CallAgentPhase.listening => 'Listening',
      CallAgentPhase.thinking => 'Thinking',
      CallAgentPhase.speaking =>
        onInterrupt != null ? 'Speaking · Tap to interrupt' : 'Speaking',
      CallAgentPhase.failed => 'Ino unavailable',
    };
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final level = audioLevel.clamp(0.0, 1.0);
    final phaseColor = switch (phase) {
      CallAgentPhase.speaking => c.accent,
      CallAgentPhase.thinking => c.working,
      CallAgentPhase.failed => c.error,
      _ => c.done,
    };

    return Center(
      key: const ValueKey('call-audio-stage'),
      child: FittedBox(
        fit: BoxFit.scaleDown,
        child: Padding(
          padding: const EdgeInsets.symmetric(horizontal: 24, vertical: 20),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              GestureDetector(
                key: const ValueKey('call-orb-tap-target'),
                behavior: HitTestBehavior.opaque,
                onTap: onInterrupt,
                child: MouseRegion(
                  cursor: onInterrupt != null
                      ? SystemMouseCursors.click
                      : MouseCursor.defer,
                  child: DecoratedBox(
                    decoration: BoxDecoration(
                      borderRadius: BorderRadius.circular(28),
                      boxShadow: [
                        BoxShadow(
                          color: phaseColor.withValues(
                            alpha: 0.18 + level * 0.18,
                          ),
                          spreadRadius: 5 + level * 12,
                          blurRadius: 12,
                        ),
                      ],
                    ),
                    child: includeIno
                        ? const UiInoTile(size: 88)
                        : Container(
                            width: 88,
                            height: 88,
                            decoration: BoxDecoration(
                              color: c.surfaceSunk,
                              shape: BoxShape.circle,
                              border: Border.all(color: phaseColor, width: 1.5),
                            ),
                            alignment: Alignment.center,
                            child: Text(
                              title.isNotEmpty ? title[0].toUpperCase() : '?',
                              style: UiType.displayStyle(
                                30,
                                color: c.textStrong,
                                weight: FontWeight.w600,
                              ),
                            ),
                          ),
                  ),
                ),
              ),
              const SizedBox(height: 14),
              Text(
                _phaseCaption,
                style: UiType.textStyle(
                  14,
                  weight: FontWeight.w500,
                  color: phase == CallAgentPhase.speaking
                      ? c.textStrong
                      : c.textMuted,
                ),
              ),
              const SizedBox(height: 14),
              SizedBox(
                height: 40,
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    for (var i = 0; i < 14; i++)
                      Container(
                        width: 4,
                        margin: const EdgeInsets.symmetric(horizontal: 2),
                        height:
                            6 +
                            30 *
                                (0.12 + level) *
                                (0.5 +
                                        0.5 *
                                            math.sin(elapsedMs / 140 + i * 0.9))
                                    .abs(),
                        decoration: BoxDecoration(
                          color: phaseColor,
                          borderRadius: BorderRadius.circular(2),
                        ),
                      ),
                  ],
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

class _TranscriptRail extends StatelessWidget {
  const _TranscriptRail({
    required this.captions,
    required this.onClose,
    this.tools = const <CallToolActivity>[],
    this.compact = false,
  });

  final List<CallCaptionEntry> captions;
  final List<CallToolActivity> tools;
  final VoidCallback onClose;
  final bool compact;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final isEmpty = captions.isEmpty && tools.isEmpty;
    return Container(
      key: const ValueKey('call-transcript-rail'),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        border: compact
            ? Border(top: BorderSide(color: c.borderHairline))
            : Border(left: BorderSide(color: c.borderHairline)),
      ),
      padding: const EdgeInsets.fromLTRB(14, 10, 10, 10),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Text(
                'TRANSCRIPT',
                style: UiType.textStyle(
                  11.5,
                  weight: FontWeight.w700,
                  color: c.textMuted,
                  letterSpacing: 0.6,
                ),
              ),
              const Spacer(),
              Tooltip(
                message: 'Close transcript',
                child: InkWell(
                  onTap: onClose,
                  borderRadius: BorderRadius.circular(UiRadius.sm),
                  child: Padding(
                    padding: const EdgeInsets.all(4),
                    child: Icon(LucideIcons.x, size: 14, color: c.textMuted),
                  ),
                ),
              ),
            ],
          ),
          const SizedBox(height: 6),
          Expanded(
            child: isEmpty
                ? Center(
                    child: Text(
                      'Live transcript will appear here.',
                      style: UiType.textStyle(12.5, color: c.textMuted),
                    ),
                  )
                : ListView(
                    children: [
                      for (var i = 0; i < captions.length; i++) ...[
                        if (i > 0) const SizedBox(height: 10),
                        Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text(
                              captions[i].speaker,
                              style: UiType.textStyle(
                                11.5,
                                weight: FontWeight.w600,
                                color: captions[i].speaker == 'You'
                                    ? c.textMuted
                                    : c.accent,
                              ),
                            ),
                            const SizedBox(height: 2),
                            Text(
                              captions[i].text,
                              style: UiType.textStyle(
                                13,
                                color: captions[i].isFinal
                                    ? c.textStrong
                                    : c.textMuted,
                                height: 1.4,
                              ),
                            ),
                          ],
                        ),
                      ],
                      if (tools.isNotEmpty) ...[
                        if (captions.isNotEmpty) const SizedBox(height: 10),
                        for (final tool in tools)
                          Padding(
                            padding: const EdgeInsets.only(bottom: 4),
                            child: Row(
                              children: [
                                Icon(
                                  switch (tool.status) {
                                    'done' => LucideIcons.check,
                                    'failed' => LucideIcons.circleAlert,
                                    _ => LucideIcons.loaderCircle,
                                  },
                                  size: 12,
                                  color: switch (tool.status) {
                                    'done' => c.done,
                                    'failed' => c.error,
                                    _ => c.accent,
                                  },
                                ),
                                const SizedBox(width: 6),
                                Expanded(
                                  child: Text(
                                    tool.label,
                                    maxLines: 1,
                                    overflow: TextOverflow.ellipsis,
                                    style: UiType.textStyle(
                                      11.5,
                                      color: c.textMuted,
                                      weight: FontWeight.w500,
                                    ),
                                  ),
                                ),
                              ],
                            ),
                          ),
                      ],
                    ],
                  ),
          ),
        ],
      ),
    );
  }
}

class _TopActionPill extends StatelessWidget {
  const _TopActionPill({
    super.key,
    required this.icon,
    this.label,
    this.tooltip,
    this.accent,
    this.onTap,
  });

  final IconData icon;
  final String? label;
  final String? tooltip;
  final Color? accent;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final pill = InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(UiRadius.sm),
      child: Container(
        padding: EdgeInsets.symmetric(
          horizontal: label != null ? 10 : 8,
          vertical: 6,
        ),
        decoration: BoxDecoration(
          color: c.surfaceSunk,
          borderRadius: BorderRadius.circular(UiRadius.sm),
          border: Border.all(color: accent ?? c.borderHairline),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(icon, size: 14, color: accent ?? c.textStrong),
            if (label != null) ...[
              const SizedBox(width: 6),
              Text(
                label!,
                maxLines: 1,
                softWrap: false,
                style: UiType.textStyle(
                  12,
                  color: accent ?? c.textStrong,
                  weight: FontWeight.w500,
                ),
              ),
            ],
          ],
        ),
      ),
    );
    return tooltip != null ? Tooltip(message: tooltip!, child: pill) : pill;
  }
}

class _ToggleControlPill extends StatelessWidget {
  const _ToggleControlPill({
    super.key,
    required this.icon,
    required this.label,
    required this.active,
    this.tooltip,
    this.onTap,
  });

  final IconData icon;
  final String label;
  final bool active;
  final String? tooltip;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final bg = active ? c.surfaceSunk : c.errorBg;
    final border = active ? c.borderHairline : c.error.withValues(alpha: 0.5);
    final fg = active ? c.textStrong : c.error;

    final body = InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(UiRadius.card),
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 10),
        decoration: BoxDecoration(
          color: bg,
          borderRadius: BorderRadius.circular(UiRadius.card),
          border: Border.all(color: border),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(icon, size: 16, color: fg),
            const SizedBox(width: 6),
            Text(
              label,
              style: UiType.textStyle(13, color: fg, weight: FontWeight.w500),
            ),
          ],
        ),
      ),
    );
    return tooltip != null ? Tooltip(message: tooltip!, child: body) : body;
  }
}

class _SplitDeviceControl extends StatelessWidget {
  const _SplitDeviceControl({
    super.key,
    required this.icon,
    required this.label,
    required this.active,
    required this.menuOpen,
    required this.onToggle,
    required this.onOpenMenu,
    required this.menuTooltip,
    this.alertWhenInactive = true,
  });

  final IconData icon;
  final String label;
  final bool active;
  final bool menuOpen;
  final VoidCallback? onToggle;
  final VoidCallback onOpenMenu;
  final String menuTooltip;
  final bool alertWhenInactive;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final showAlert = !active && alertWhenInactive;
    final bg = showAlert ? c.errorBg : c.surfaceSunk;
    final border = menuOpen
        ? c.accent
        : (showAlert ? c.error.withValues(alpha: 0.5) : c.borderHairline);
    final fg = showAlert ? c.error : (active ? c.textStrong : c.textMuted);

    return Container(
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(UiRadius.card),
        border: Border.all(color: border),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          InkWell(
            onTap: onToggle,
            borderRadius: const BorderRadius.horizontal(
              left: Radius.circular(UiRadius.card),
            ),
            child: Padding(
              padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 10),
              child: Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  Icon(icon, size: 16, color: fg),
                  const SizedBox(width: 6),
                  Text(
                    label,
                    style: UiType.textStyle(
                      13,
                      color: fg,
                      weight: FontWeight.w500,
                    ),
                  ),
                ],
              ),
            ),
          ),
          Container(width: 1, height: 22, color: border),
          Tooltip(
            message: menuTooltip,
            child: InkWell(
              onTap: onOpenMenu,
              borderRadius: const BorderRadius.horizontal(
                right: Radius.circular(UiRadius.card),
              ),
              child: Padding(
                padding: const EdgeInsets.symmetric(
                  horizontal: 8,
                  vertical: 10,
                ),
                child: Icon(
                  menuOpen ? LucideIcons.chevronDown : LucideIcons.chevronUp,
                  size: 14,
                  color: menuOpen ? c.accent : fg,
                ),
              ),
            ),
          ),
        ],
      ),
    );
  }
}

class _ParticipantCard extends StatelessWidget {
  const _ParticipantCard({
    required this.participant,
    this.mirror = false,
    this.compact = false,
  });

  final Participant participant;
  final bool mirror;
  final bool compact;

  VideoTrack? _activeVideoTrack() {
    for (final pub in participant.videoTrackPublications) {
      if (pub.track is VideoTrack && !pub.muted) {
        return pub.track as VideoTrack;
      }
    }
    return null;
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final track = _activeVideoTrack();
    final label = participant.name.isNotEmpty
        ? participant.name
        : participant.identity;
    final speaking = participant.isSpeaking;
    final micMuted = isParticipantAudioMuted(participant);

    return AnimatedContainer(
      duration: UiMotionTokens.fast,
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(UiRadius.card),
        border: Border.all(
          color: speaking ? c.accent : c.borderHairline,
          width: speaking ? 2 : 1,
        ),
      ),
      clipBehavior: Clip.antiAlias,
      child: Stack(
        fit: StackFit.expand,
        children: [
          if (track != null)
            VideoTrackRenderer(
              track,
              fit: VideoViewFit.cover,
              mirrorMode: mirror
                  ? VideoViewMirrorMode.mirror
                  : VideoViewMirrorMode.off,
            )
          else
            Center(
              child: Container(
                width: compact ? 52 : 84,
                height: compact ? 52 : 84,
                decoration: BoxDecoration(
                  color: c.surfaceSunk,
                  shape: BoxShape.circle,
                  border: Border.all(
                    color: speaking ? c.accent : c.borderHairline,
                    width: speaking ? 2 : 1,
                  ),
                ),
                alignment: Alignment.center,
                child: Text(
                  label.isNotEmpty ? label[0].toUpperCase() : '?',
                  style: UiType.displayStyle(
                    compact ? 20 : 30,
                    color: c.textStrong,
                    weight: FontWeight.w600,
                  ),
                ),
              ),
            ),
          Positioned(
            left: 12,
            right: 12,
            bottom: 12,
            child: Align(
              alignment: Alignment.bottomLeft,
              child: Container(
                padding: const EdgeInsets.symmetric(
                  horizontal: 10,
                  vertical: 5,
                ),
                decoration: BoxDecoration(
                  color: c.surfacePage.withValues(alpha: 0.78),
                  borderRadius: BorderRadius.circular(UiRadius.sm),
                  border: Border.all(color: c.borderHairline),
                ),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    if (micMuted) ...[
                      Icon(LucideIcons.micOff, color: c.error, size: 12),
                      const SizedBox(width: 6),
                    ],
                    Flexible(
                      child: Text(
                        label,
                        maxLines: 1,
                        style: UiType.textStyle(
                          12,
                          color: c.textStrong,
                          weight: FontWeight.w500,
                        ),
                        overflow: TextOverflow.ellipsis,
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ),
        ],
      ),
    );
  }
}
