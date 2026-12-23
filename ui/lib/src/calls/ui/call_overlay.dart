import 'dart:async';

import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../core/friendly_error_formatter.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../media/audio_out.dart';
import '../../media/mic_stream.dart';
import '../../media/talk_socket.dart';
import '../domain/call_session.dart';
import '../domain/call_state.dart';
import '../transport/call_gateway.dart';
import '../transport/livekit_call_session.dart';
import '../transport/talk_ws_call_session.dart';
import 'call_stage_view.dart';

final class CallLaunchResult {
  const CallLaunchResult({this.closeHandle, this.error});

  final VoidCallback? closeHandle;
  final FriendlyError? error;
}

VoidCallback showCallOverlay({
  required BuildContext context,
  required CallSession session,
  String? callTitle,
  VoidCallback? onClosed,
}) {
  final overlay = Overlay.of(context, rootOverlay: true);
  final minimized = ValueNotifier<bool>(false);
  late final OverlayEntry entry;
  var closing = false;

  Future<void> closeCall() async {
    if (closing) return;
    closing = true;
    await session.disconnect();
    if (entry.mounted) entry.remove();
    session.dispose();
    minimized.dispose();
    onClosed?.call();
  }

  final stage = CallStageView(
    session: session,
    callTitle: callTitle,
    onMinimize: () => minimized.value = true,
    onClose: () => unawaited(closeCall()),
  );

  entry = OverlayEntry(
    builder: (_) => ValueListenableBuilder<bool>(
      valueListenable: minimized,
      builder: (_, isMin, _) => Stack(
        fit: StackFit.expand,
        children: [
          Positioned.fill(
            child: Offstage(
              offstage: isMin,
              child: IgnorePointer(ignoring: isMin, child: stage),
            ),
          ),
          if (isMin)
            Positioned(
              right: 20,
              bottom: 48,
              child: ValueListenableBuilder<CallState>(
                valueListenable: session.state,
                builder: (_, st, _) => _MinimizedCallPill(
                  title: callTitle ?? st.callTitle,
                  durationLabel: st.isConnected ? _fmt(st.elapsed) : null,
                  micEnabled: st.micEnabled,
                  onToggleMic: () => unawaited(session.toggleMic()),
                  onExpand: () => minimized.value = false,
                  onHangUp: () => unawaited(closeCall()),
                ),
              ),
            ),
        ],
      ),
    ),
  );

  overlay.insert(entry);
  return () => unawaited(closeCall());
}

VoidCallback showLiveKitCallOverlay({
  required BuildContext context,
  required CallGateway gateway,
  required String conversationId,
  required String callTitle,
  bool includeIno = true,
  bool initialVideoEnabled = false,
  String? roomId,
  String? hostBrain,
  String? conversationHost,
  String? inviteCode,
  String? displayName,
  VoidCallback? onClosed,
}) {
  final session = LiveKitCallSession(
    gateway: gateway,
    conversationId: conversationId,
    callTitle: callTitle,
    hostBrain: hostBrain,
    conversationHost: conversationHost,
    displayName: displayName,
    initialVideoEnabled: initialVideoEnabled,
  );
  final close = showCallOverlay(
    context: context,
    session: session,
    callTitle: callTitle,
    onClosed: onClosed,
  );
  unawaited(
    session.connect(
      roomId: roomId,
      inviteCode: inviteCode,
      includeIno: includeIno,
    ),
  );
  return close;
}

Future<CallLaunchResult> executeCallLaunch({
  required BuildContext context,
  required CallGateway? gateway,
  required String conversationId,
  required String callTitle,
  bool videoEnabled = false,
  bool includeIno = true,
  String? mode,
  String? hostBrain,
  String? conversationHost,
  String? roomId,
  String? displayName,
  Future<TalkSocket> Function(String conversationId)? talkConnector,
  MicStream Function()? createMicStream,
  AudioOut Function()? createAudioOut,
  VoidCallback? onClosed,
}) async {
  if (gateway == null) {
    return const CallLaunchResult(
      error: FriendlyError(
        summary: 'Connect to an IntoChat runtime or Cloud to start a call.',
      ),
    );
  }
  try {
    final plan = await gateway.startCall(
      conversationId: conversationId,
      mode: mode,
      includeIno: includeIno,
      roomId: roomId,
      videoEnabled: videoEnabled,
      hostBrain: hostBrain,
    );
    if (!context.mounted) return const CallLaunchResult();
    if (plan.launchKind == CallLaunchKind.websocketTalk &&
        talkConnector != null &&
        createMicStream != null &&
        createAudioOut != null) {
      final session = TalkWsCallSession(
        conversationId: conversationId,
        callTitle: callTitle,
        connectSocket: () => talkConnector(conversationId),
        mic: createMicStream(),
        out: createAudioOut(),
      );
      final close = showCallOverlay(
        context: context,
        session: session,
        callTitle: callTitle,
        onClosed: onClosed,
      );
      unawaited(session.connect());
      return CallLaunchResult(closeHandle: close);
    }
    if (plan.launchKind == CallLaunchKind.unavailable) {
      return CallLaunchResult(
        error: FriendlyError(
          summary: plan.unavailableReason ?? 'Call service is not available.',
        ),
      );
    }
    final close = showLiveKitCallOverlay(
      context: context,
      gateway: gateway,
      conversationId: conversationId,
      callTitle: callTitle,
      includeIno: plan.includeIno,
      initialVideoEnabled: videoEnabled || plan.videoEnabled,
      roomId: plan.roomId ?? roomId,
      hostBrain: plan.hostBrain ?? hostBrain,
      conversationHost: plan.conversationBrain ?? conversationHost,
      displayName: displayName,
      onClosed: onClosed,
    );
    return CallLaunchResult(closeHandle: close);
  } catch (e) {
    return CallLaunchResult(
      error: FriendlyErrorFormatter.format(e, action: 'start call'),
    );
  }
}

class _MinimizedCallPill extends StatelessWidget {
  const _MinimizedCallPill({
    required this.title,
    required this.durationLabel,
    required this.micEnabled,
    required this.onToggleMic,
    required this.onExpand,
    required this.onHangUp,
  });

  final String title;
  final String? durationLabel;
  final bool micEnabled;
  final VoidCallback onToggleMic;
  final VoidCallback onExpand;
  final VoidCallback onHangUp;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Material(
      color: c.elevated,
      elevation: 6,
      borderRadius: BorderRadius.circular(999),
      child: Padding(
        padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 6),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            InkWell(
              onTap: onExpand,
              child: Text(
                durationLabel == null ? title : '$title · $durationLabel',
                style: UiType.textStyle(
                  12.5,
                  weight: FontWeight.w600,
                  color: c.strong,
                ),
              ),
            ),
            const SizedBox(width: 8),
            IconButton(
              icon: Icon(
                micEnabled ? LucideIcons.mic : LucideIcons.micOff,
                size: 16,
              ),
              onPressed: onToggleMic,
            ),
            IconButton(
              icon: Icon(LucideIcons.phoneOff, size: 16, color: c.error),
              onPressed: onHangUp,
            ),
          ],
        ),
      ),
    );
  }
}

String _fmt(Duration d) {
  final m = d.inMinutes.toString().padLeft(2, '0');
  final s = (d.inSeconds % 60).toString().padLeft(2, '0');
  return '$m:$s';
}
