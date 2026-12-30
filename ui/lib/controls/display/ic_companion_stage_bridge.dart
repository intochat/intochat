import 'package:flutter/foundation.dart';
import 'package:flutter/widgets.dart';

typedef StageAnchorSyncCallback = void Function({
  required String stageKey,
  required String mascotId,
  required bool dockedExternally,
  required Offset haloCenterLogical,
  required double haloSize,
  required bool reducedMotion,
  String? statusLabel,
});

/// Inherited bridge allowing [IcMascotStage] to coordinate seamless
/// cross-window Step-Out / Fly-Back choreography with [IntoChatApp] and the
/// native desktop host window runner.
final class CompanionStageBridge extends InheritedWidget {
  const CompanionStageBridge({
    super.key,
    required this.onSyncStageAnchor,
    required this.onUnregisterStageAnchor,
    required this.orbDockedLocally,
    required super.child,
  });

  final StageAnchorSyncCallback onSyncStageAnchor;
  final VoidCallback onUnregisterStageAnchor;
  final ValueListenable<bool> orbDockedLocally;

  static CompanionStageBridge? maybeOf(BuildContext context) =>
      context.dependOnInheritedWidgetOfExactType<CompanionStageBridge>();

  @override
  bool updateShouldNotify(CompanionStageBridge oldWidget) =>
      onSyncStageAnchor != oldWidget.onSyncStageAnchor ||
      onUnregisterStageAnchor != oldWidget.onUnregisterStageAnchor ||
      orbDockedLocally != oldWidget.orbDockedLocally;
}
