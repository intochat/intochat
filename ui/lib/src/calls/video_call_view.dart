import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:livekit_client/livekit_client.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import 'call_api.dart';
import 'livekit_call_controller.dart';
import 'media_device_controller.dart';

/// Peer & group video call view backed by LiveKit.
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

  /// Optional injected controller (useful for widget tests).
  final LiveKitCallController? controller;

  @override
  State<VideoCallView> createState() => _VideoCallViewState();
}

class _VideoCallViewState extends State<VideoCallView> {
  late final LiveKitCallController _controller;
  late final MediaDeviceController _devices;
  late final bool _ownsController;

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
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('Invite link copied: $fullUrl')),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('Could not create invite link: $e')),
      );
    }
  }

  Future<void> _showDevicePicker() async {
    await _devices.refreshDevices();
    if (!mounted) return;
    await showModalBottomSheet<void>(
      context: context,
      backgroundColor: const Color(0xFF1A1C20),
      builder: (ctx) => ListenableBuilder(
        listenable: _devices,
        builder: (ctx, _) => SafeArea(
          child: Padding(
            padding: const EdgeInsets.all(16),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                const Text(
                  'Audio & Video Devices',
                  style: TextStyle(color: Colors.white, fontSize: 16, fontWeight: FontWeight.w600),
                ),
                const SizedBox(height: 12),
                _DeviceDropdown(
                  label: 'Microphone',
                  devices: _devices.audioInputs,
                  selected: _devices.selectedAudioInput,
                  onSelected: _devices.selectAudioInput,
                ),
                const SizedBox(height: 10),
                _DeviceDropdown(
                  label: 'Speaker',
                  devices: _devices.audioOutputs,
                  selected: _devices.selectedAudioOutput,
                  onSelected: _devices.selectAudioOutput,
                ),
                const SizedBox(height: 10),
                _DeviceDropdown(
                  label: 'Camera',
                  devices: _devices.videoInputs,
                  selected: _devices.selectedVideoInput,
                  onSelected: _devices.selectVideoInput,
                ),
              ],
            ),
          ),
        ),
      ),
    );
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
    final theme = Theme.of(context);
    final remotes = _controller.remoteParticipants;
    final local = _controller.localParticipant;

    return Scaffold(
      backgroundColor: Colors.black,
      appBar: AppBar(
        backgroundColor: Colors.black87,
        foregroundColor: Colors.white,
        automaticallyImplyLeading: false,
        title: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(widget.callTitle),
            if (_controller.roomId != null)
              Text(
                '${_controller.allParticipants.length} in call',
                style: theme.textTheme.labelSmall?.copyWith(color: Colors.white70),
              ),
          ],
        ),
        actions: [
          IconButton(
            tooltip: 'Select microphone, speaker, and camera',
            icon: const Icon(LucideIcons.slidersHorizontal),
            onPressed: _showDevicePicker,
          ),
          IconButton(
            tooltip: 'Copy invite link for a friend',
            icon: const Icon(LucideIcons.userPlus),
            onPressed: _controller.roomId != null ? _copyInviteLink : null,
          ),
          if (widget.onMinimize != null)
            IconButton(
              tooltip: 'Minimize call',
              icon: const Icon(LucideIcons.minimize2),
              onPressed: widget.onMinimize,
            ),
        ],
      ),
      body: Column(
        children: [
          if (_controller.isConnecting) const LinearProgressIndicator(),
          if (_controller.isReconnecting)
            Container(
              width: double.infinity,
              color: Colors.amber.shade800,
              padding: const EdgeInsets.symmetric(vertical: 6, horizontal: 12),
              child: const Text(
                'Reconnecting...',
                textAlign: TextAlign.center,
                style: TextStyle(color: Colors.white),
              ),
            ),
          if (_controller.error != null)
            Container(
              width: double.infinity,
              color: theme.colorScheme.errorContainer,
              padding: const EdgeInsets.symmetric(vertical: 8, horizontal: 12),
              child: Text(
                _controller.error!,
                style: TextStyle(color: theme.colorScheme.onErrorContainer),
              ),
            ),
          Expanded(
            child: _buildStage(context, local, remotes),
          ),
          SafeArea(
            top: false,
            child: Padding(
              padding: const EdgeInsets.symmetric(vertical: 16, horizontal: 20),
              child: Row(
                mainAxisAlignment: MainAxisAlignment.center,
                children: [
                  IconButton.filledTonal(
                    onPressed: _controller.isConnected ? _controller.toggleMic : null,
                    icon: Icon(
                      _controller.isMicEnabled ? LucideIcons.mic : LucideIcons.micOff,
                    ),
                    tooltip: _controller.isMicEnabled ? 'Mute mic' : 'Unmute mic',
                  ),
                  const SizedBox(width: 12),
                  IconButton.filledTonal(
                    onPressed: _controller.isConnected ? _controller.toggleCamera : null,
                    icon: Icon(
                      _controller.isCameraEnabled
                          ? LucideIcons.video
                          : LucideIcons.videoOff,
                    ),
                    tooltip: _controller.isCameraEnabled
                        ? 'Turn camera off'
                        : 'Turn camera on',
                  ),
                  const SizedBox(width: 12),
                  IconButton.filledTonal(
                    onPressed: _controller.isConnected && _controller.isCameraEnabled
                        ? _controller.switchCamera
                        : null,
                    icon: const Icon(LucideIcons.switchCamera),
                    tooltip: 'Switch camera',
                  ),
                  const SizedBox(width: 16),
                  FilledButton.icon(
                    style: FilledButton.styleFrom(
                      backgroundColor: theme.colorScheme.error,
                      foregroundColor: theme.colorScheme.onError,
                    ),
                    onPressed: _endCall,
                    icon: const Icon(LucideIcons.phoneOff),
                    label: const Text('End Call'),
                  ),
                ],
              ),
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildStage(
    BuildContext context,
    LocalParticipant? local,
    List<RemoteParticipant> remotes,
  ) {
    if (!_controller.isConnected && _controller.isConnecting) {
      return const Center(
        child: Text(
          'Joining video call...',
          style: TextStyle(color: Colors.white70),
        ),
      );
    }

    // 1:1 layout: remote full-bleed + local corner PiP.
    if (remotes.length == 1) {
      return Stack(
        fit: StackFit.expand,
        children: [
          _ParticipantTile(participant: remotes.first),
          if (local != null)
            Positioned(
              right: 16,
              bottom: 16,
              width: 140,
              height: 196,
              child: ClipRRect(
                borderRadius: BorderRadius.circular(12),
                child: DecoratedBox(
                  decoration: BoxDecoration(
                    border: Border.all(color: Colors.white24),
                    borderRadius: BorderRadius.circular(12),
                  ),
                  child: _ParticipantTile(participant: local, mirror: true),
                ),
              ),
            ),
        ],
      );
    }

    // Waiting alone or group call (2+ remotes): adaptive grid.
    final participants = _controller.allParticipants;
    if (participants.isEmpty) {
      return const Center(
        child: Text(
          'Waiting for participants...',
          style: TextStyle(color: Colors.white70),
        ),
      );
    }

    final crossAxisCount = participants.length <= 1
        ? 1
        : participants.length <= 4
            ? 2
            : 3;

    return GridView.builder(
      padding: const EdgeInsets.all(12),
      gridDelegate: SliverGridDelegateWithFixedCrossAxisCount(
        crossAxisCount: crossAxisCount,
        crossAxisSpacing: 12,
        mainAxisSpacing: 12,
        childAspectRatio: 4 / 3,
      ),
      itemCount: participants.length,
      itemBuilder: (context, index) {
        final participant = participants[index];
        return ClipRRect(
          borderRadius: BorderRadius.circular(12),
          child: _ParticipantTile(
            participant: participant,
            mirror: participant is LocalParticipant,
          ),
        );
      },
    );
  }
}

class _ParticipantTile extends StatelessWidget {
  const _ParticipantTile({
    required this.participant,
    this.mirror = false,
  });

  final Participant participant;
  final bool mirror;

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
    final label = participant.name.isNotEmpty
        ? participant.name
        : participant.identity;
    final speaking = participant.isSpeaking;

    return DecoratedBox(
      decoration: BoxDecoration(
        color: const Color(0xFF1A1C20),
        border: Border.all(
          color: speaking ? Colors.greenAccent : Colors.white12,
          width: speaking ? 2 : 1,
        ),
      ),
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
              child: CircleAvatar(
                radius: 32,
                backgroundColor: Colors.white12,
                child: Text(
                  label.isNotEmpty ? label[0].toUpperCase() : '?',
                  style: const TextStyle(color: Colors.white, fontSize: 24),
                ),
              ),
            ),
          Positioned(
            left: 8,
            bottom: 8,
            child: Container(
              padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
              decoration: BoxDecoration(
                color: Colors.black54,
                borderRadius: BorderRadius.circular(6),
              ),
              child: Text(
                label,
                style: const TextStyle(color: Colors.white, fontSize: 12),
                overflow: TextOverflow.ellipsis,
              ),
            ),
          ),
        ],
      ),
    );
  }
}

class _DeviceDropdown extends StatelessWidget {
  const _DeviceDropdown({
    required this.label,
    required this.devices,
    required this.selected,
    required this.onSelected,
  });

  final String label;
  final List<MediaDevice> devices;
  final MediaDevice? selected;
  final Future<void> Function(MediaDevice device) onSelected;

  @override
  Widget build(BuildContext context) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(label, style: const TextStyle(color: Colors.white70, fontSize: 12)),
        const SizedBox(height: 4),
        DropdownButtonFormField<String>(
          initialValue: selected?.deviceId,
          dropdownColor: const Color(0xFF262930),
          style: const TextStyle(color: Colors.white, fontSize: 13),
          decoration: const InputDecoration(
            isDense: true,
            border: OutlineInputBorder(),
            enabledBorder: OutlineInputBorder(
              borderSide: BorderSide(color: Colors.white24),
            ),
          ),
          items: devices
              .map(
                (d) => DropdownMenuItem<String>(
                  value: d.deviceId,
                  child: Text(
                    d.label.isNotEmpty ? d.label : d.deviceId,
                    overflow: TextOverflow.ellipsis,
                  ),
                ),
              )
              .toList(growable: false),
          onChanged: (id) {
            if (id == null) return;
            final match = devices.where((d) => d.deviceId == id).firstOrNull;
            if (match != null) {
              unawaited(onSelected(match));
            }
          },
        ),
      ],
    );
  }
}
