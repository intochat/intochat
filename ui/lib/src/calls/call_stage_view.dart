import 'dart:async';
import 'dart:math' as math;

import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:livekit_client/livekit_client.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../core/friendly_error_banner.dart';
import '../core/friendly_error_formatter.dart';
import '../primitives/primitives.dart';
import '../theme/colors/ui_colors.dart';
import '../theme/mix/ui_theme.dart';
import '../theme/tokens/ui_shadows.dart';
import '../theme/tokens/ui_tokens.dart';
import '../widgets/ino/living_mascot.dart';
import 'call_api.dart';
import 'domain/call_turn_model.dart';
import 'livekit_call_controller.dart';
import 'media_device_controller.dart';
import 'screen_collab_overlay.dart';
import 'screen_share_picker_dialog.dart';
import 'talk_call_session_controller.dart';

part 'call_stage_panels.dart';
part 'call_stage_panels_rail.dart';
part 'call_stage_controls.dart';
part 'call_stage_view_snapshot.dart';
part 'call_stage_view_layout.dart';
part 'call_stage_view_chrome.dart';
part 'call_stage_view_overlays.dart';
part 'call_stage_view_dock.dart';
part 'call_stage_view_device_panel.dart';

bool isParticipantAudioMuted(Participant participant) {
  if (participant.isMicrophoneEnabled()) return false;
  for (final pub in participant.audioTrackPublications) {
    if (!pub.muted && (pub.subscribed || participant is LocalParticipant)) {
      return false;
    }
  }
  return true;
}

final Color _kVoiceStageSurface = UiColors.linearCarbonDark.surface;
final Color _kVoiceStageTile = UiColors.linearCarbonDark.elevated;
final Color _kVoiceStagePrimary = UiColors.linearCarbonDark.accent;
final Color _kVoiceStagePrimaryOnDark = UiColors.linearCarbonDark.accent;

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
    this.onSwitchModel,
    this.onRetry,
    this.activeControlLabel,
    this.onTakeOver,
  });

  final CallSessionController session;
  final CallApi? api;
  final String? callTitle;
  final bool? includeIno;
  final MediaDeviceController? devices;
  final VoidCallback? onClose;
  final VoidCallback? onMinimize;
  final VoidCallback? onSwitchModel;
  final VoidCallback? onRetry;
  final String? activeControlLabel;
  final VoidCallback? onTakeOver;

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
  bool _showTranscript = true;
  String? _inviteError;
  _DeviceMenuKind _openMenu = _DeviceMenuKind.none;

  CallSessionController get _session => widget.session;

  String get _resolvedTitle {
    final explicit = widget.callTitle?.trim();
    if (explicit != null && explicit.isNotEmpty) return explicit;
    return _session.callTitle;
  }

  bool get _wantsIno => (widget.includeIno ?? false) || _session.includeIno;

  void _updateState(VoidCallback fn) => setState(fn);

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
      unawaited(_devices.refreshDevices());
    }
    if (!mounted) return;
    final nextSnapshot = _renderSnapshot();
    if (nextSnapshot == _lastRenderSnapshot) return;
    _lastRenderSnapshot = nextSnapshot;
    setState(() {});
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
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final rawStatusError = _inviteError ?? _session.error ?? _devices.lastError;
    final statusError = rawStatusError == null
        ? null
        : FriendlyErrorFormatter.format(
            rawStatusError,
            action: _inviteError != null
                ? 'create a call invite'
                : 'connect to the call',
          );
    final dispatchError = _session.agentDispatchError?.trim();
    final hasDispatchError = dispatchError != null && dispatchError.isNotEmpty;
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
    final takeoverTarget = _resolveTakeoverTarget(activeTools);

    return CallbackShortcuts(
      bindings: {
        const SingleActivator(LogicalKeyboardKey.escape): () {
          if (_openMenu != _DeviceMenuKind.none) {
            setState(() => _openMenu = _DeviceMenuKind.none);
          }
        },
      },
      child: Material(
        color: isVideoStage ? c.surfacePage : _kVoiceStageSurface,
        child: SafeArea(
          child: LayoutBuilder(
            builder: (context, constraints) => _buildStageScaffoldBody(
              c,
              tokens,
              constraints,
              showInoBadge: showInoBadge,
              showInoWaitingBanner: showInoWaitingBanner,
              warningText: warningText,
              statusError: statusError,
              isVideoStage: isVideoStage,
              captions: captions,
              activeTools: activeTools,
              takeoverTarget: takeoverTarget,
            ),
          ),
        ),
      ),
    );
  }
}
