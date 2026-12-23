import 'package:flutter/material.dart';
import 'package:livekit_client/livekit_client.dart'
    show VideoTrack, VideoTrackRenderer;

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../domain/call_session.dart';
import '../domain/call_state.dart';
import 'call_controls_bar.dart';

class CallStageView extends StatelessWidget {
  const CallStageView({
    super.key,
    required this.session,
    this.callTitle,
    this.onClose,
    this.onMinimize,
  });

  final CallSession session;
  final String? callTitle;
  final VoidCallback? onClose;
  final VoidCallback? onMinimize;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return ValueListenableBuilder<CallState>(
      valueListenable: session.state,
      builder: (context, state, _) {
        final title = (callTitle != null && callTitle!.trim().isNotEmpty)
            ? callTitle!.trim()
            : state.callTitle;
        return Material(
          color: c.surface,
          child: SafeArea(
            child: Column(
              children: [
                _Header(title: title, state: state),
                if (state.error != null)
                  _ErrorStrip(
                    error: state.error!,
                    onDismiss: session.clearError,
                  ),
                Expanded(
                  child: state.hasAnyVideo
                      ? _VideoGrid(participants: state.participants)
                      : _AudioStage(state: state),
                ),
                if (state.captions.isNotEmpty)
                  _CaptionsStrip(captions: state.captions),
                Padding(
                  padding: const EdgeInsets.only(bottom: 18, top: 8),
                  child: CallControlsBar(
                    session: session,
                    state: state,
                    onHangUp: onClose,
                    onMinimize: onMinimize,
                  ),
                ),
              ],
            ),
          ),
        );
      },
    );
  }
}

class _Header extends StatelessWidget {
  const _Header({required this.title, required this.state});

  final String title;
  final CallState state;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final status = switch (state.phase) {
      CallPhase.connecting => 'Connecting...',
      CallPhase.reconnecting => 'Reconnecting...',
      CallPhase.connected =>
        state.includeIno ? 'Ino · ${state.agentPhase.name}' : 'Connected',
      CallPhase.ended => 'Ended',
      CallPhase.failed => 'Failed',
    };
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 20, vertical: 14),
      child: Row(
        children: [
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  title,
                  style: UiType.textStyle(
                    16,
                    weight: FontWeight.w600,
                    color: c.strong,
                  ),
                ),
                Text(status, style: UiType.textStyle(12, color: c.muted)),
              ],
            ),
          ),
        ],
      ),
    );
  }
}

class _ErrorStrip extends StatelessWidget {
  const _ErrorStrip({required this.error, required this.onDismiss});

  final String error;
  final VoidCallback onDismiss;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      margin: const EdgeInsets.symmetric(horizontal: 20, vertical: 6),
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
      decoration: BoxDecoration(
        color: c.error.withValues(alpha: 0.16),
        borderRadius: BorderRadius.circular(10),
      ),
      child: Row(
        children: [
          Expanded(
            child: Text(
              error,
              maxLines: 2,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(12, color: c.error),
            ),
          ),
          TextButton(onPressed: onDismiss, child: const Text('Dismiss')),
        ],
      ),
    );
  }
}

class _VideoGrid extends StatelessWidget {
  const _VideoGrid({required this.participants});

  final List<CallParticipant> participants;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return GridView.builder(
      padding: const EdgeInsets.all(16),
      gridDelegate: SliverGridDelegateWithFixedCrossAxisCount(
        crossAxisCount: participants.length <= 1 ? 1 : 2,
        crossAxisSpacing: 12,
        mainAxisSpacing: 12,
        childAspectRatio: 16 / 10,
      ),
      itemCount: participants.length,
      itemBuilder: (_, i) {
        final p = participants[i];
        final track = (p.screenTrack ?? p.videoTrack);
        return ClipRRect(
          borderRadius: BorderRadius.circular(14),
          child: Container(
            color: c.elevated,
            child: Stack(
              fit: StackFit.expand,
              children: [
                if (track is VideoTrack)
                  VideoTrackRenderer(track)
                else
                  Center(
                    child: Text(
                      p.name,
                      style: UiType.textStyle(
                        17,
                        weight: FontWeight.w600,
                        color: c.strong,
                      ),
                    ),
                  ),
                Positioned(
                  left: 10,
                  bottom: 10,
                  child: Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 8,
                      vertical: 4,
                    ),
                    decoration: BoxDecoration(
                      color: Colors.black54,
                      borderRadius: BorderRadius.circular(6),
                    ),
                    child: Text(
                      p.name,
                      style: UiType.textStyle(11.5, color: Colors.white),
                    ),
                  ),
                ),
              ],
            ),
          ),
        );
      },
    );
  }
}

class _AudioStage extends StatelessWidget {
  const _AudioStage({required this.state});

  final CallState state;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Center(
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          Container(
            width: 84,
            height: 84,
            decoration: BoxDecoration(
              shape: BoxShape.circle,
              color: c.accent.withValues(alpha: 0.18),
              border: Border.all(color: c.accent, width: 2),
            ),
            child: Center(
              child: Text(
                state.includeIno
                    ? 'Ino'
                    : state.callTitle.characters.first.toUpperCase(),
                style: UiType.textStyle(
                  20,
                  weight: FontWeight.w700,
                  color: c.strong,
                ),
              ),
            ),
          ),
          const SizedBox(height: 12),
          Text(
            state.includeIno ? state.agentPhase.name : state.phase.name,
            style: UiType.textStyle(13, color: c.muted),
          ),
        ],
      ),
    );
  }
}

class _CaptionsStrip extends StatelessWidget {
  const _CaptionsStrip({required this.captions});

  final List<CallCaption> captions;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final latest = captions.last;
    return Container(
      margin: const EdgeInsets.symmetric(horizontal: 24, vertical: 6),
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 8),
      decoration: BoxDecoration(
        color: c.elevated,
        borderRadius: BorderRadius.circular(10),
      ),
      child: Text(
        '${latest.speaker}: ${latest.text}',
        maxLines: 2,
        overflow: TextOverflow.ellipsis,
        style: UiType.textStyle(12.5, color: c.body),
      ),
    );
  }
}
