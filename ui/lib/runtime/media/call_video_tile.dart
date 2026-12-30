import 'package:flutter/foundation.dart';
import 'package:flutter/widgets.dart';
import 'package:livekit_client/livekit_client.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/runtime/media/livekit_call_bridge.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

typedef CallVideoSurfaceBuilder = Widget Function(
  BuildContext context,
  CallVideoTrackInfo trackInfo,
);

/// Inherited scope exposing live LiveKit video tracks to Calls Studio stage tiles.
final class CallVideoTrackScope extends InheritedWidget {
  const CallVideoTrackScope({
    super.key,
    required this.videoTracks,
    this.videoBuilder,
    required super.child,
  });

  final ValueListenable<List<CallVideoTrackInfo>> videoTracks;
  final CallVideoSurfaceBuilder? videoBuilder;

  static CallVideoTrackScope? maybeOf(BuildContext context) =>
      context.dependOnInheritedWidgetOfExactType<CallVideoTrackScope>();

  @override
  bool updateShouldNotify(CallVideoTrackScope oldWidget) =>
      videoTracks != oldWidget.videoTracks ||
      videoBuilder != oldWidget.videoBuilder;
}

/// Renders a live LiveKit video track inside a Calls Studio participant tile
/// when an active video track matches [tileKey], and falls back to [fallback]
/// cleanly when audio-only or camera is off.
final class CallVideoTile extends StatelessWidget {
  const CallVideoTile({
    super.key,
    required this.tileKey,
    required this.fallback,
  });

  final String tileKey;
  final Widget fallback;

  static bool isVideoStageTileKey(String key) =>
      key == 'tile:you' ||
      key == 'tile:screen:you' ||
      key.startsWith('tile:peer:') ||
      key.startsWith('tile:screen:');

  static Widget wrapIfStageTile({
    required BuildContext context,
    required String key,
    required Widget panel,
  }) {
    if (!isVideoStageTileKey(key)) return panel;
    if (CallVideoTrackScope.maybeOf(context) == null) return panel;
    return CallVideoTile(tileKey: key, fallback: panel);
  }

  static CallVideoTrackInfo? matchTrack(
    String tileKey,
    List<CallVideoTrackInfo> tracks,
  ) {
    if (tracks.isEmpty) return null;
    if (tileKey == 'tile:you') {
      for (final info in tracks) {
        if (info.isLocal && !info.isScreenShare) return info;
      }
      return null;
    }
    if (tileKey == 'tile:screen:you') {
      for (final info in tracks) {
        if (info.isLocal && info.isScreenShare) return info;
      }
      return null;
    }
    if (tileKey.startsWith('tile:peer:')) {
      final peer = tileKey.substring('tile:peer:'.length).trim().toLowerCase();
      if (peer.isEmpty) return null;
      CallVideoTrackInfo? screenFallback;
      for (final info in tracks) {
        if (!info.isLocal && info.participantKey.trim().toLowerCase() == peer) {
          if (!info.isScreenShare) return info;
          screenFallback ??= info;
        }
      }
      return screenFallback;
    }
    if (tileKey.startsWith('tile:screen:')) {
      final peer = tileKey
          .substring('tile:screen:'.length)
          .trim()
          .toLowerCase();
      if (peer.isEmpty) return null;
      for (final info in tracks) {
        if (!info.isLocal &&
            info.isScreenShare &&
            info.participantKey.trim().toLowerCase() == peer) {
          return info;
        }
      }
    }
    return null;
  }

  @override
  Widget build(BuildContext context) {
    final scope = CallVideoTrackScope.maybeOf(context);
    if (scope == null) return fallback;

    return ValueListenableBuilder<List<CallVideoTrackInfo>>(
      valueListenable: scope.videoTracks,
      builder: (ctx, tracks, _) {
        final match = matchTrack(tileKey, tracks);
        if (match == null) return fallback;
        final t = IcTheme.of(ctx);
        final surface = scope.videoBuilder != null
            ? scope.videoBuilder!(ctx, match)
            : VideoTrackRenderer(
                match.track,
                fit: match.isScreenShare
                    ? VideoViewFit.contain
                    : VideoViewFit.cover,
              );
        return Container(
          key: ValueKey('video:$tileKey'),
          clipBehavior: Clip.antiAlias,
          decoration: BoxDecoration(
            color: t.colors.surface,
            borderRadius: BorderRadius.circular(t.radii.card),
            border: Border.all(color: t.colors.border),
          ),
          child: AspectRatio(
            aspectRatio: 16 / 9,
            child: Stack(
              fit: StackFit.expand,
              children: [
                surface,
                Positioned(
                  top: t.space.p10,
                  left: t.space.p10,
                  child: Row(
                    mainAxisSize: MainAxisSize.min,
                    spacing: t.space.p6,
                    children: [
                      IcBadge(
                        label: match.participantName,
                        tone: match.isLocal
                            ? IcStatusTone.accent
                            : IcStatusTone.neutral,
                      ),
                      if (match.isScreenShare)
                        const IcBadge(
                          label: 'Screen Share',
                          tone: IcStatusTone.done,
                        ),
                    ],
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
