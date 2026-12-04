import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:livekit_client/livekit_client.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import 'call_api.dart';
import 'livekit_call_controller.dart';
import 'media_device_controller.dart';

// IntoChat Warm Ink Studio palette (aligned with DESIGN.md dark tokens).
const _bgCanvas = Color(0xFF110F0B);
const _surfaceCard = Color(0xFF1D1914);
const _surfacePill = Color(0xFF2A251E);
const _borderHairline = Color(0xFF423B31);
const _textStrong = Color(0xFFFBFAF7);
const _textMuted = Color(0xFF9C9182);
const _accentBlue = Color(0xFF4B7DFF);
const _liveGreen = Color(0xFF12A150);
const _warningAmber = Color(0xFFF5A524);
const _dangerRed = Color(0xFFE0402F);

/// Redesigned IntoChat Studio voice & video huddle view backed by LiveKit.
/// Features floating top bar, speaking-aware participant stage, and inline
/// split-button Microphone / Speaker / Camera device pickers.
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
    _controller = widget.controller ??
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
        setState(() => _elapsed += const Duration(seconds: 1));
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
    final remotes = _controller.remoteParticipants;
    final local = _controller.localParticipant;
    final statusError = _inviteError ?? _controller.error ?? _devices.lastError;
    final warningText = _controller.agentDispatchError ?? _controller.inoError;
    final showInoBadge =
        _controller.isInoConnected || _controller.inoState != null;
    final captions = _controller.captions;
    final activeTools = _controller.activeTools;

    return Material(
      color: _bgCanvas,
      child: SafeArea(
        child: Stack(
          children: [
            Column(
              children: [
                _buildTopBar(),
                if (_controller.isConnecting)
                  const LinearProgressIndicator(
                    minHeight: 2,
                    color: _accentBlue,
                    backgroundColor: _surfaceCard,
                  ),
                if (showInoBadge ||
                    !_controller.canPlaybackAudio ||
                    warningText != null)
                  Padding(
                    padding: const EdgeInsets.fromLTRB(16, 6, 16, 0),
                    child: Wrap(
                      spacing: 8,
                      runSpacing: 6,
                      alignment: WrapAlignment.center,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      children: [
                        if (showInoBadge) _buildInoStateBadge(),
                        if (!_controller.canPlaybackAudio)
                          _buildAudioUnlockButton(),
                        if (warningText != null) _buildWarningPill(warningText),
                      ],
                    ),
                  ),
                if (statusError != null)
                  Container(
                    margin: const EdgeInsets.fromLTRB(20, 8, 20, 0),
                    padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 8),
                    decoration: BoxDecoration(
                      color: _dangerRed.withValues(alpha: 0.16),
                      borderRadius: BorderRadius.circular(10),
                      border: Border.all(color: _dangerRed.withValues(alpha: 0.4)),
                    ),
                    child: Row(
                      children: [
                        const Icon(LucideIcons.circleAlert, color: _dangerRed, size: 16),
                        const SizedBox(width: 8),
                        Expanded(
                          child: Text(
                            statusError,
                            style: const TextStyle(color: _textStrong, fontSize: 12),
                          ),
                        ),
                      ],
                    ),
                  ),
                Expanded(
                  child: Padding(
                    padding: const EdgeInsets.fromLTRB(16, 12, 16, 10),
                    child: _buildStage(local, remotes),
                  ),
                ),
                if (activeTools.isNotEmpty) _buildToolChipsBar(activeTools),
                if (captions.isNotEmpty) _buildCaptionBar(captions),
                _buildControlDock(),
              ],
            ),
            if (_openMenu != _DeviceMenuKind.none) ...[
              Positioned.fill(
                child: GestureDetector(
                  behavior: HitTestBehavior.translucent,
                  onTap: () => setState(() => _openMenu = _DeviceMenuKind.none),
                ),
              ),
              Positioned(
                left: 20,
                right: 20,
                bottom: 84,
                child: Center(child: _buildInlineDevicePanel()),
              ),
            ],
          ],
        ),
      ),
    );
  }

  Widget _buildInlineDevicePanel() {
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
        color: _surfaceCard,
        elevation: 12,
        borderRadius: BorderRadius.circular(14),
        child: Container(
          decoration: BoxDecoration(
            borderRadius: BorderRadius.circular(14),
            border: Border.all(color: _borderHairline),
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
                  style: const TextStyle(
                    color: _textMuted,
                    fontSize: 11,
                    fontWeight: FontWeight.w700,
                    letterSpacing: 0.6,
                  ),
                ),
              ),
              if (devices.isEmpty)
                Padding(
                  padding: const EdgeInsets.fromLTRB(14, 4, 14, 10),
                  child: Text(
                    'No $title devices found',
                    style: const TextStyle(color: _textMuted, fontSize: 13),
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
                          padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
                          child: Row(
                            children: [
                              Icon(
                                isSelected ? LucideIcons.check : LucideIcons.circle,
                                size: 14,
                                color: isSelected ? _accentBlue : Colors.transparent,
                              ),
                              const SizedBox(width: 10),
                              Expanded(
                                child: Text(
                                  d.label.isNotEmpty ? d.label : d.deviceId,
                                  overflow: TextOverflow.ellipsis,
                                  style: TextStyle(
                                    color: _textStrong,
                                    fontSize: 13,
                                    fontWeight: isSelected ? FontWeight.w600 : FontWeight.w400,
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

  Widget _buildTopBar() {
    final count = _controller.allParticipants.length;
    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 12, 16, 6),
      child: Row(
        children: [
          Container(
            width: 8,
            height: 8,
            decoration: BoxDecoration(
              color: _controller.isConnected ? _liveGreen : Colors.amber,
              shape: BoxShape.circle,
            ),
          ),
          const SizedBox(width: 8),
          Flexible(
            child: Text(
              widget.callTitle,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: const TextStyle(
                color: _textStrong,
                fontSize: 15,
                fontWeight: FontWeight.w600,
                letterSpacing: -0.2,
              ),
            ),
          ),
          const SizedBox(width: 8),
          Flexible(
            child: Container(
              padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
              decoration: BoxDecoration(
                color: _surfacePill,
                borderRadius: BorderRadius.circular(999),
                border: Border.all(color: _borderHairline),
              ),
              child: Text(
                _controller.isConnected
                    ? '${_formatDuration(_elapsed)} · $count in call'
                    : 'Connecting…',
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: const TextStyle(
                  color: _textMuted,
                  fontSize: 12,
                  fontFeatures: [FontFeature.tabularFigures()],
                ),
              ),
            ),
          ),
          const SizedBox(width: 8),
          _TopActionPill(
            icon: _copiedInvite ? LucideIcons.check : LucideIcons.userPlus,
            label: _copiedInvite ? 'Copied' : 'Invite',
            accent: _copiedInvite ? _liveGreen : null,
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

  Widget _buildInoStateBadge() {
    final rawState = _controller.inoState ?? 'listening';
    final (label, color, icon) = switch (rawState) {
      'thinking' => ('Ino · Thinking', _warningAmber, LucideIcons.sparkles),
      'speaking' => ('Ino · Speaking', _accentBlue, LucideIcons.audioLines),
      _ => ('Ino · Listening', _liveGreen, LucideIcons.ear),
    };
    return Container(
      key: const ValueKey('ino-state-badge'),
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
      decoration: BoxDecoration(
        color: color.withValues(alpha: 0.16),
        borderRadius: BorderRadius.circular(999),
        border: Border.all(color: color.withValues(alpha: 0.5)),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(icon, size: 13, color: color),
          const SizedBox(width: 6),
          Text(
            label,
            style: const TextStyle(
              color: _textStrong,
              fontSize: 12,
              fontWeight: FontWeight.w600,
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildAudioUnlockButton() {
    return OutlinedButton.icon(
      key: const ValueKey('audio-unlock-cta'),
      style: OutlinedButton.styleFrom(
        foregroundColor: _textStrong,
        backgroundColor: _accentBlue.withValues(alpha: 0.18),
        side: BorderSide(color: _accentBlue.withValues(alpha: 0.6)),
        padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 6),
        minimumSize: Size.zero,
        tapTargetSize: MaterialTapTargetSize.shrinkWrap,
        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(999)),
      ),
      onPressed: () => unawaited(_controller.enableAudioPlayback()),
      icon: const Icon(LucideIcons.volume2, size: 14, color: _accentBlue),
      label: const Text(
        'Enable Audio',
        style: TextStyle(fontSize: 12, fontWeight: FontWeight.w600),
      ),
    );
  }

  Widget _buildWarningPill(String message) {
    return ConstrainedBox(
      constraints: const BoxConstraints(maxWidth: 420),
      child: Container(
        key: const ValueKey('ino-warning-pill'),
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
        decoration: BoxDecoration(
          color: _warningAmber.withValues(alpha: 0.14),
          borderRadius: BorderRadius.circular(999),
          border: Border.all(color: _warningAmber.withValues(alpha: 0.45)),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            const Icon(LucideIcons.triangleAlert, size: 13, color: _warningAmber),
            const SizedBox(width: 6),
            Flexible(
              child: Text(
                message,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: const TextStyle(color: _textStrong, fontSize: 12),
              ),
            ),
          ],
        ),
      ),
    );
  }

  Widget _buildToolChipsBar(List<CallToolActivity> tools) {
    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 0, 16, 8),
      child: Wrap(
        key: const ValueKey('ino-tool-chips'),
        spacing: 8,
        runSpacing: 6,
        alignment: WrapAlignment.center,
        children: [
          for (final tool in tools) _buildToolChip(tool),
        ],
      ),
    );
  }

  Widget _buildToolChip(CallToolActivity tool) {
    final (color, icon) = switch (tool.status) {
      'done' => (_liveGreen, LucideIcons.check),
      'failed' => (_dangerRed, LucideIcons.circleAlert),
      _ => (_accentBlue, LucideIcons.loaderCircle),
    };
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
      decoration: BoxDecoration(
        color: _surfaceCard,
        borderRadius: BorderRadius.circular(999),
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
              style: const TextStyle(
                color: _textStrong,
                fontSize: 11,
                fontWeight: FontWeight.w500,
              ),
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildCaptionBar(List<CallCaptionEntry> captions) {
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
            color: _surfaceCard.withValues(alpha: 0.94),
            borderRadius: BorderRadius.circular(12),
            border: Border.all(color: _borderHairline),
          ),
          child: Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(
                '${latest.speaker}: ',
                style: const TextStyle(
                  color: _accentBlue,
                  fontSize: 12,
                  fontWeight: FontWeight.w600,
                ),
              ),
              Expanded(
                child: Text(
                  latest.text,
                  maxLines: 2,
                  overflow: TextOverflow.ellipsis,
                  style: TextStyle(
                    color: latest.isFinal ? _textStrong : _textMuted,
                    fontSize: 12,
                    fontStyle: latest.isFinal ? FontStyle.normal : FontStyle.italic,
                  ),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }

  Widget _buildStage(LocalParticipant? local, List<RemoteParticipant> remotes) {
    if (remotes.isEmpty && local == null) {
      return Center(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            Container(
              width: 72,
              height: 72,
              decoration: BoxDecoration(
                color: _surfaceCard,
                shape: BoxShape.circle,
                border: Border.all(color: _borderHairline),
              ),
              child: const Icon(LucideIcons.radio, color: _accentBlue, size: 30),
            ),
            const SizedBox(height: 14),
            Text(
              _controller.isConnecting ? 'Joining huddle…' : 'Waiting for others to join',
              style: const TextStyle(color: _textMuted, fontSize: 14),
            ),
          ],
        ),
      );
    }

    if (remotes.isEmpty && local != null) {
      return _ParticipantCard(participant: local, mirror: true);
    }

    if (remotes.length == 1 && local != null) {
      return Stack(
        children: [
          Positioned.fill(child: _ParticipantCard(participant: remotes.first)),
          Positioned(
            right: 16,
            bottom: 16,
            width: 200,
            height: 136,
            child: _ParticipantCard(participant: local, mirror: true, compact: true),
          ),
        ],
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

  Widget _buildControlDock() {
    final showAskIno =
        widget.includeIno || _controller.includeIno || _controller.isInoConnected;
    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 4, 16, 16),
      child: Center(
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
          decoration: BoxDecoration(
            color: _surfaceCard,
            borderRadius: BorderRadius.circular(20),
            border: Border.all(color: _borderHairline),
          ),
          child: Wrap(
            spacing: 10,
            runSpacing: 8,
            alignment: WrapAlignment.center,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              _SplitDeviceControl(
                icon: _controller.isMicEnabled ? LucideIcons.mic : LucideIcons.micOff,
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
                icon: _controller.isCameraEnabled ? LucideIcons.video : LucideIcons.videoOff,
                label: _controller.isCameraEnabled ? 'Camera' : 'Cam Off',
                active: _controller.isCameraEnabled,
                menuOpen: _openMenu == _DeviceMenuKind.camera,
                onToggle: _controller.isConnected ? _controller.toggleCamera : null,
                onOpenMenu: () => _toggleDeviceMenu(_DeviceMenuKind.camera),
                menuTooltip: 'Switch Camera',
              ),
              if (showAskIno)
                OutlinedButton.icon(
                  key: const ValueKey('ask-ino-button'),
                  style: OutlinedButton.styleFrom(
                    foregroundColor: _textStrong,
                    backgroundColor: _controller.pushToAskActive
                        ? _accentBlue.withValues(alpha: 0.25)
                        : _surfacePill,
                    side: BorderSide(
                      color: _controller.pushToAskActive
                          ? _accentBlue
                          : _borderHairline,
                    ),
                    padding: const EdgeInsets.symmetric(
                      horizontal: 12,
                      vertical: 10,
                    ),
                    shape: RoundedRectangleBorder(
                      borderRadius: BorderRadius.circular(14),
                    ),
                  ),
                  onPressed: () => unawaited(
                    _controller.sendPushToAsk(
                      active: !_controller.pushToAskActive,
                    ),
                  ),
                  icon: const Icon(
                    LucideIcons.sparkles,
                    size: 15,
                    color: _accentBlue,
                  ),
                  label: Text(
                    _controller.pushToAskActive ? 'Asking Ino' : 'Ask Ino',
                    style: const TextStyle(
                      fontSize: 13,
                      fontWeight: FontWeight.w500,
                    ),
                  ),
                ),
              FilledButton.icon(
                style: FilledButton.styleFrom(
                  backgroundColor: _dangerRed,
                  foregroundColor: Colors.white,
                  padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 12),
                  shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(14)),
                ),
                onPressed: _endCall,
                icon: const Icon(LucideIcons.phoneOff, size: 16),
                label: const Text('Leave', style: TextStyle(fontWeight: FontWeight.w600)),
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
    return InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(10),
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
        decoration: BoxDecoration(
          color: _surfacePill,
          borderRadius: BorderRadius.circular(10),
          border: Border.all(color: accent ?? _borderHairline),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(icon, size: 14, color: accent ?? _textStrong),
            const SizedBox(width: 6),
            Text(
              label,
              style: TextStyle(
                color: accent ?? _textStrong,
                fontSize: 12,
                fontWeight: FontWeight.w500,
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
    final bg = active ? _surfacePill : _dangerRed.withValues(alpha: 0.18);
    final border = menuOpen
        ? _accentBlue
        : (active ? _borderHairline : _dangerRed.withValues(alpha: 0.5));
    final fg = active ? _textStrong : const Color(0xFFF3A99F);

    return Container(
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(14),
        border: Border.all(color: border),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          InkWell(
            onTap: onToggle,
            borderRadius: const BorderRadius.horizontal(left: Radius.circular(13)),
            child: Padding(
              padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 10),
              child: Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  Icon(icon, size: 16, color: fg),
                  const SizedBox(width: 6),
                  Text(label, style: TextStyle(color: fg, fontSize: 13, fontWeight: FontWeight.w500)),
                ],
              ),
            ),
          ),
          Container(width: 1, height: 22, color: border),
          Tooltip(
            message: menuTooltip,
            child: InkWell(
              onTap: onOpenMenu,
              borderRadius: const BorderRadius.horizontal(right: Radius.circular(13)),
              child: Padding(
                padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 10),
                child: Icon(
                  menuOpen ? LucideIcons.chevronDown : LucideIcons.chevronUp,
                  size: 14,
                  color: menuOpen ? _accentBlue : fg,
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
    return Tooltip(
      message: menuTooltip,
      child: InkWell(
        onTap: onOpenMenu,
        borderRadius: BorderRadius.circular(14),
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 10),
          decoration: BoxDecoration(
            color: _surfacePill,
            borderRadius: BorderRadius.circular(14),
            border: Border.all(color: menuOpen ? _accentBlue : _borderHairline),
          ),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(icon, size: 16, color: _textStrong),
              const SizedBox(width: 6),
              Text(label, style: const TextStyle(color: _textStrong, fontSize: 13, fontWeight: FontWeight.w500)),
              const SizedBox(width: 4),
              Icon(
                menuOpen ? LucideIcons.chevronDown : LucideIcons.chevronUp,
                size: 14,
                color: menuOpen ? _accentBlue : _textMuted,
              ),
            ],
          ),
        ),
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
    final track = _activeVideoTrack();
    final label = participant.name.isNotEmpty ? participant.name : participant.identity;
    final speaking = participant.isSpeaking;
    final micMuted = !participant.isMicrophoneEnabled();

    return AnimatedContainer(
      duration: const Duration(milliseconds: 160),
      decoration: BoxDecoration(
        color: _surfaceCard,
        borderRadius: BorderRadius.circular(16),
        border: Border.all(
          color: speaking ? _accentBlue : _borderHairline,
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
              mirrorMode: mirror ? VideoViewMirrorMode.mirror : VideoViewMirrorMode.off,
            )
          else
            Center(
              child: Container(
                width: compact ? 52 : 84,
                height: compact ? 52 : 84,
                decoration: BoxDecoration(
                  color: _surfacePill,
                  shape: BoxShape.circle,
                  border: Border.all(
                    color: speaking ? _accentBlue : _borderHairline,
                    width: speaking ? 2 : 1,
                  ),
                ),
                alignment: Alignment.center,
                child: Text(
                  label.isNotEmpty ? label[0].toUpperCase() : '?',
                  style: TextStyle(
                    color: _textStrong,
                    fontSize: compact ? 20 : 30,
                    fontWeight: FontWeight.w600,
                  ),
                ),
              ),
            ),
          Positioned(
            left: 12,
            bottom: 12,
            child: Container(
              padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
              decoration: BoxDecoration(
                color: _bgCanvas.withValues(alpha: 0.78),
                borderRadius: BorderRadius.circular(8),
                border: Border.all(color: _borderHairline),
              ),
              child: Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  if (micMuted) ...[
                    const Icon(LucideIcons.micOff, color: _dangerRed, size: 12),
                    const SizedBox(width: 6),
                  ],
                  Flexible(
                    child: Text(
                      label,
                      style: const TextStyle(color: _textStrong, fontSize: 12, fontWeight: FontWeight.w500),
                      overflow: TextOverflow.ellipsis,
                    ),
                  ),
                ],
              ),
            ),
          ),
        ],
      ),
    );
  }
}
