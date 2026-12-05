import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:livekit_client/livekit_client.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../core/friendly_error_banner.dart';
import '../core/friendly_error_formatter.dart';
import '../theme/ui_colors.dart';
import '../theme/ui_theme.dart';
import '../theme/ui_tokens.dart';
import 'call_api.dart';
import 'livekit_call_controller.dart';
import 'media_device_controller.dart';

/// IntoChat Studio voice & video huddle view backed by LiveKit (`DESIGN.md §13.5`).
///
/// Strictly tokenized onto Warm Ink & Paper (`UiColors` / `UiType` / `UiRadius`):
/// zero raw hex literals, zero raw Material palette colors, zero colour status dots,
/// zero italics, and all errors sanitized through [FriendlyErrorFormatter] into
/// bounded [FriendlyErrorBanner].
class VideoCallView extends StatefulWidget {
  const VideoCallView({
    super.key,
    required this.api,
    required this.conversationId,
    required this.callTitle,
    this.roomId,
    this.includeIno = false,
    this.initialVideoEnabled = true,
    this.displayName,
    this.onClose,
    this.onMinimize,
    this.controller,
  });

  final CallApi api;
  final String conversationId;
  final String callTitle;
  final String? roomId;
  final bool includeIno;
  final bool initialVideoEnabled;
  final String? displayName;
  final VoidCallback? onClose;
  final VoidCallback? onMinimize;
  final LiveKitCallController? controller;

  @override
  State<VideoCallView> createState() => _VideoCallViewState();
}

enum _DeviceMenuKind { none, mic, speaker, camera }

class _VideoCallViewState extends State<VideoCallView> {
  late final LiveKitCallController _controller;
  late final MediaDeviceController _devices;
  late final bool _ownsController;
  Timer? _clockTimer;
  Duration _elapsed = Duration.zero;
  bool _copiedInvite = false;
  String? _inviteError;
  _DeviceMenuKind _openMenu = _DeviceMenuKind.none;

  @override
  void initState() {
    super.initState();
    _ownsController = widget.controller == null;
    _controller =
        widget.controller ??
        LiveKitCallController(
          api: widget.api,
          conversationId: widget.conversationId,
          initialVideoEnabled: widget.initialVideoEnabled,
          displayName: widget.displayName,
        );
    _devices = MediaDeviceController(room: _controller.room);
    _controller.addListener(_onChanged);
    _devices.addListener(_onChanged);
    unawaited(_devices.refreshDevices());
    _clockTimer = Timer.periodic(const Duration(seconds: 1), (_) {
      if (_controller.isConnected && mounted) {
        setState(() {
          if (_controller.connectedAt == null) {
            _elapsed += const Duration(seconds: 1);
          }
        });
      }
    });
    if (_ownsController) {
      unawaited(
        _controller.connect(
          roomId: widget.roomId,
          includeIno: widget.includeIno,
        ),
      );
    }
  }

  void _onChanged() {
    _devices.attachRoom(_controller.room);
    if (mounted) setState(() {});
  }

  Duration get _currentElapsed =>
      _controller.connectedAt != null ? _controller.elapsed : _elapsed;

  String _formatDuration(Duration d) {
    final m = d.inMinutes.remainder(60).toString().padLeft(2, '0');
    final s = d.inSeconds.remainder(60).toString().padLeft(2, '0');
    return d.inHours > 0 ? '${d.inHours}:$m:$s' : '$m:$s';
  }

  Future<void> _copyInviteLink() async {
    final roomId = _controller.roomId;
    if (roomId == null || roomId.isEmpty) return;
    try {
      final invite = await widget.api.createInvite(
        roomId: roomId,
        conversationId: widget.conversationId,
      );
      final fullUrl = widget.api.baseUri.resolve(invite.joinPath).toString();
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
    await _controller.disconnect();
    if (widget.onClose != null) {
      widget.onClose!();
    } else if (mounted) {
      await Navigator.of(context).maybePop();
    }
  }

  @override
  void dispose() {
    _clockTimer?.cancel();
    _controller.removeListener(_onChanged);
    _devices.removeListener(_onChanged);
    _devices.dispose();
    if (_ownsController) {
      _controller.dispose();
    }
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    // Call stage always renders in Warm Ink dark studio mode (`DESIGN.md §13.5`)
    // via official `UiTheme.intochat(Brightness.dark)` tokens.
    return Theme(
      data: UiTheme.intochat(Brightness.dark),
      child: Builder(
        builder: (stageContext) {
          final c = UiColors.of(stageContext);
          final remotes = _controller.remoteParticipants;
          final local = _controller.localParticipant;
          final rawStatusError =
              _inviteError ?? _controller.error ?? _devices.lastError;
          final statusError = rawStatusError == null
              ? null
              : FriendlyErrorFormatter.format(
                  rawStatusError,
                  action: _inviteError != null
                      ? 'create a call invite'
                      : 'connect to the call',
                );
          final wantsIno = widget.includeIno || _controller.includeIno;
          final dispatchError = _controller.agentDispatchError?.trim();
          final hasDispatchError =
              dispatchError != null && dispatchError.isNotEmpty;
          final inoError = _controller.inoError?.trim();
          final hasInoError = inoError != null && inoError.isNotEmpty;
          final warningText = hasDispatchError
              ? 'Ino failed to join: $dispatchError'
              : (hasInoError ? inoError : null);
          final showInoBadge =
              _controller.isInoConnected || _controller.inoState != null;
          final showInoWaitingBanner =
              wantsIno &&
              !showInoBadge &&
              !hasDispatchError &&
              statusError == null;
          final inoFailedToJoinWithoutError =
              _controller.isConnected && !_controller.agentDispatched;
          final captions = _controller.captions;
          final activeTools = _controller.activeTools;

          return Material(
            color: c.surfacePage,
            child: SafeArea(
              child: LayoutBuilder(
                builder: (context, constraints) {
                  final compactHeight =
                      constraints.hasBoundedHeight &&
                      constraints.maxHeight < 360;
                  final statusStrip =
                      (showInoBadge ||
                          showInoWaitingBanner ||
                          !_controller.canPlaybackAudio ||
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
                                _buildInoWaitingBanner(
                                  c,
                                  failed: inoFailedToJoinWithoutError,
                                ),
                              if (!_controller.canPlaybackAudio)
                                _buildAudioUnlockButton(c),
                              if (warningText != null)
                                _buildWarningPill(c, warningText),
                            ],
                          ),
                        )
                      : null;

                  final stageContent = Padding(
                    padding: const EdgeInsets.fromLTRB(16, 12, 16, 10),
                    child: _buildStage(c, local, remotes),
                  );

                  final body = compactHeight
                      ? SingleChildScrollView(
                          child: Column(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              _buildTopBar(c),
                              if (_controller.isConnecting)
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
                                  onDismiss: _inviteError != null
                                      ? () =>
                                          setState(() => _inviteError = null)
                                      : null,
                                ),
                              SizedBox(height: 160, child: stageContent),
                              if (activeTools.isNotEmpty)
                                _buildToolChipsBar(c, activeTools),
                              if (captions.isNotEmpty)
                                _buildCaptionBar(c, captions),
                              _buildControlDock(c),
                            ],
                          ),
                        )
                      : Column(
                          children: [
                            _buildTopBar(c),
                            if (_controller.isConnecting)
                              LinearProgressIndicator(
                                minHeight: 2,
                                color: c.accent,
                                backgroundColor: c.surfaceCard,
                              ),
                            ?statusStrip,
                            if (statusError != null)
                              FriendlyErrorBanner(
                                key: const ValueKey('video-call-error-banner'),
                                error: statusError,
                                margin: const EdgeInsets.fromLTRB(
                                  20,
                                  8,
                                  20,
                                  0,
                                ),
                                detailsTitle: 'Call diagnostics',
                                onDismiss: _inviteError != null
                                    ? () => setState(() => _inviteError = null)
                                    : null,
                              ),
                            Expanded(child: stageContent),
                            if (activeTools.isNotEmpty)
                              _buildToolChipsBar(c, activeTools),
                            if (captions.isNotEmpty)
                              _buildCaptionBar(c, captions),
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
          );
        },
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
                    'No $title devices found',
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
                                  d.label.isNotEmpty ? d.label : d.deviceId,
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

  Widget _buildTopBar(UiColors c) {
    final count = _controller.allParticipants.length;
    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 12, 16, 6),
      child: Row(
        children: [
          Expanded(
            child: Row(
              children: [
                Icon(
                  _controller.isConnected
                      ? LucideIcons.radio
                      : LucideIcons.loaderCircle,
                  size: 15,
                  color: _controller.isConnected ? c.done : c.working,
                ),
                const SizedBox(width: 8),
                Flexible(
                  flex: 2,
                  child: Text(
                    widget.callTitle,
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
                      _controller.isConnected
                          ? '${_formatDuration(_currentElapsed)} · $count in call'
                          : 'Connecting…',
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
            icon: _copiedInvite ? LucideIcons.check : LucideIcons.userPlus,
            label: _copiedInvite ? 'Copied' : 'Invite',
            accent: _copiedInvite ? c.done : null,
            onTap: _controller.roomId != null ? _copyInviteLink : null,
          ),
          if (widget.onMinimize != null) ...[
            const SizedBox(width: 6),
            _TopActionPill(
              icon: LucideIcons.minimize2,
              label: 'Minimize',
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

  Widget _buildInoStateBadge(UiColors c) {
    final rawState = _controller.inoState ?? 'listening';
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
      onPressed: () => unawaited(_controller.enableAudioPlayback()),
      icon: Icon(LucideIcons.volume2, size: 14, color: c.accent),
      label: Text(
        'Enable Audio',
        style: UiType.textStyle(12, weight: FontWeight.w600, color: c.textStrong),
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

  Widget _buildToolChipsBar(UiColors c, List<CallToolActivity> tools) {
    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 0, 16, 8),
      child: Wrap(
        key: const ValueKey('ino-tool-chips'),
        spacing: 8,
        runSpacing: 6,
        alignment: WrapAlignment.center,
        children: [for (final tool in tools) _buildToolChip(c, tool)],
      ),
    );
  }

  Widget _buildToolChip(UiColors c, CallToolActivity tool) {
    final (color, icon) = switch (tool.status) {
      'done' => (c.done, LucideIcons.check),
      'failed' => (c.error, LucideIcons.circleAlert),
      _ => (c.accent, LucideIcons.loaderCircle),
    };
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(UiRadius.pill),
        border: Border.all(color: color.withValues(alpha: 0.5)),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(icon, size: 12, color: color),
          const SizedBox(width: 6),
          ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 220),
            child: Text(
              tool.label,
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
    );
  }

  Widget _buildCaptionBar(UiColors c, List<CallCaptionEntry> captions) {
    final latest = captions.last;
    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 0, 16, 8),
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 640),
        child: Container(
          key: const ValueKey('live-caption-bar'),
          width: double.infinity,
          padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 8),
          decoration: BoxDecoration(
            color: c.surfaceCard.withValues(alpha: 0.94),
            borderRadius: BorderRadius.circular(UiRadius.input),
            border: Border.all(color: c.borderHairline),
          ),
          child: Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(
                '${latest.speaker}: ',
                style: UiType.textStyle(
                  12,
                  color: c.accent,
                  weight: FontWeight.w600,
                ),
              ),
              Expanded(
                child: Text(
                  latest.text,
                  maxLines: 2,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    12,
                    color: latest.isFinal ? c.textStrong : c.textMuted,
                  ),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }

  Widget _buildStage(
    UiColors c,
    LocalParticipant? local,
    List<RemoteParticipant> remotes,
  ) {
    if (remotes.isEmpty && local == null) {
      return Center(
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
                  child: Icon(LucideIcons.radio, color: c.accent, size: 30),
                ),
                const SizedBox(height: 14),
                Text(
                  _controller.isConnecting
                      ? 'Joining huddle…'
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
      return _ParticipantCard(participant: local, mirror: true);
    }

    if (remotes.length == 1 && local != null) {
      return LayoutBuilder(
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

    final participants = _controller.allParticipants;
    final crossAxisCount = participants.length <= 4 ? 2 : 3;
    return GridView.builder(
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
    final showAskIno =
        widget.includeIno || _controller.includeIno || _controller.isInoConnected;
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
              _SplitDeviceControl(
                icon: _controller.isMicEnabled
                    ? LucideIcons.mic
                    : LucideIcons.micOff,
                label: _controller.isMicEnabled ? 'Mic' : 'Muted',
                active: _controller.isMicEnabled,
                menuOpen: _openMenu == _DeviceMenuKind.mic,
                onToggle: _controller.isConnected ? _controller.toggleMic : null,
                onOpenMenu: () => _toggleDeviceMenu(_DeviceMenuKind.mic),
                menuTooltip: 'Switch Microphone',
              ),
              _DeviceMenuPill(
                icon: LucideIcons.volume2,
                label: 'Speaker',
                menuOpen: _openMenu == _DeviceMenuKind.speaker,
                onOpenMenu: () => _toggleDeviceMenu(_DeviceMenuKind.speaker),
                menuTooltip: 'Switch Speaker',
              ),
              _SplitDeviceControl(
                icon: _controller.isCameraEnabled
                    ? LucideIcons.video
                    : LucideIcons.videoOff,
                label: _controller.isCameraEnabled ? 'Camera' : 'Cam Off',
                active: _controller.isCameraEnabled,
                menuOpen: _openMenu == _DeviceMenuKind.camera,
                onToggle:
                    _controller.isConnected ? _controller.toggleCamera : null,
                onOpenMenu: () => _toggleDeviceMenu(_DeviceMenuKind.camera),
                menuTooltip: 'Switch Camera',
              ),
              if (showAskIno)
                OutlinedButton.icon(
                  key: const ValueKey('ask-ino-button'),
                  style: OutlinedButton.styleFrom(
                    foregroundColor: c.textStrong,
                    backgroundColor: _controller.pushToAskActive
                        ? c.accent.withValues(alpha: 0.25)
                        : c.surfaceSunk,
                    side: BorderSide(
                      color: _controller.pushToAskActive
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
                    _controller.sendPushToAsk(
                      active: !_controller.pushToAskActive,
                    ),
                  ),
                  icon: Icon(
                    LucideIcons.sparkles,
                    size: 15,
                    color: c.accent,
                  ),
                  label: Text(
                    _controller.pushToAskActive ? 'Asking Ino' : 'Ask Ino',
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

class _TopActionPill extends StatelessWidget {
  const _TopActionPill({
    required this.icon,
    required this.label,
    this.accent,
    this.onTap,
  });

  final IconData icon;
  final String label;
  final Color? accent;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(UiRadius.sm),
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
        decoration: BoxDecoration(
          color: c.surfaceSunk,
          borderRadius: BorderRadius.circular(UiRadius.sm),
          border: Border.all(color: accent ?? c.borderHairline),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(icon, size: 14, color: accent ?? c.textStrong),
            const SizedBox(width: 6),
            Text(
              label,
              style: UiType.textStyle(
                12,
                color: accent ?? c.textStrong,
                weight: FontWeight.w500,
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _SplitDeviceControl extends StatelessWidget {
  const _SplitDeviceControl({
    required this.icon,
    required this.label,
    required this.active,
    required this.menuOpen,
    required this.onToggle,
    required this.onOpenMenu,
    required this.menuTooltip,
  });

  final IconData icon;
  final String label;
  final bool active;
  final bool menuOpen;
  final VoidCallback? onToggle;
  final VoidCallback onOpenMenu;
  final String menuTooltip;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final bg = active ? c.surfaceSunk : c.errorBg;
    final border = menuOpen
        ? c.accent
        : (active ? c.borderHairline : c.error.withValues(alpha: 0.5));
    final fg = active ? c.textStrong : c.error;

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
                padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 10),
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

class _DeviceMenuPill extends StatelessWidget {
  const _DeviceMenuPill({
    required this.icon,
    required this.label,
    required this.menuOpen,
    required this.onOpenMenu,
    required this.menuTooltip,
  });

  final IconData icon;
  final String label;
  final bool menuOpen;
  final VoidCallback onOpenMenu;
  final String menuTooltip;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Tooltip(
      message: menuTooltip,
      child: InkWell(
        onTap: onOpenMenu,
        borderRadius: BorderRadius.circular(UiRadius.card),
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 10),
          decoration: BoxDecoration(
            color: c.surfaceSunk,
            borderRadius: BorderRadius.circular(UiRadius.card),
            border: Border.all(color: menuOpen ? c.accent : c.borderHairline),
          ),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(icon, size: 16, color: c.textStrong),
              const SizedBox(width: 6),
              Text(
                label,
                style: UiType.textStyle(
                  13,
                  color: c.textStrong,
                  weight: FontWeight.w500,
                ),
              ),
              const SizedBox(width: 4),
              Icon(
                menuOpen ? LucideIcons.chevronDown : LucideIcons.chevronUp,
                size: 14,
                color: menuOpen ? c.accent : c.textMuted,
              ),
            ],
          ),
        ),
      ),
    );
  }
}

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
