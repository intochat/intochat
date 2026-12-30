import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_live_status.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_progress_bar.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Non-blocking Day-0 Wave 1 hydration pill docked above ChatComposerBar
/// (FigCraft Page 21). Shows smooth progress, MB/s, ETA, 1-click Instant Bridge
/// opt-in, and clean "100% Private Local AI Ready" handoff.
final class IcHydrationBanner extends StatelessWidget {
  const IcHydrationBanner({
    super.key,
    required this.modelName,
    required this.progress,
    this.isReady = false,
    this.isVerifying = false,
    this.speedLabel,
    this.etaLabel,
    this.onInstantBridge,
    this.onImportOfflinePack,
    this.onDismiss,
  });

  final String modelName;
  final double progress;
  final bool isReady;
  final bool isVerifying;
  final String? speedLabel;
  final String? etaLabel;
  final VoidCallback? onInstantBridge;
  final VoidCallback? onImportOfflinePack;
  final VoidCallback? onDismiss;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final pct = (progress.clamp(0.0, 1.0) * 100).round();
    final headline = isReady
        ? '100% Private Local AI Ready · $modelName'
        : isVerifying
        ? 'Verifying SHA-256 · $modelName…'
        : 'Preparing private local AI · $modelName · $pct%';
    final meta = [
      if (!isReady && speedLabel != null && speedLabel!.isNotEmpty) speedLabel!,
      if (!isReady && etaLabel != null && etaLabel!.isNotEmpty) etaLabel!,
    ].join(' · ');

    return IcLiveStatus(
      child: Container(
        padding: EdgeInsets.symmetric(
          horizontal: t.space.p12,
          vertical: t.space.p8,
        ),
        decoration: BoxDecoration(
          color: isReady ? t.colors.doneSoft : t.colors.vellumPill,
          borderRadius: BorderRadius.circular(t.radii.card),
          border: Border.all(
            color: isReady ? t.colors.done : t.colors.borderStrong,
          ),
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: t.space.p6,
          children: [
            Wrap(
              spacing: t.space.p8,
              runSpacing: t.space.p6,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                Text(
                  headline,
                  style: t.type.captionStrong.copyWith(
                    color: isReady ? t.colors.done : t.colors.ink,
                  ),
                ),
                if (meta.isNotEmpty)
                  IcBadge(label: meta, tone: IcStatusTone.thinking),
                if (!isReady && onInstantBridge != null)
                  IcButton(
                    semanticsId: 'hydration/btn:instant-bridge',
                    label: 'Chat now (Instant Bridge)',
                    icon: 'sparkles',
                    size: IcControlSize.sm,
                    tone: IcButtonTone.primary,
                    onPressed: onInstantBridge,
                  ),
                if (!isReady && onImportOfflinePack != null)
                  IcButton(
                    semanticsId: 'hydration/btn:import-pack',
                    label: 'Import Pack',
                    icon: 'folder-open',
                    size: IcControlSize.sm,
                    tone: IcButtonTone.ghost,
                    onPressed: onImportOfflinePack,
                  ),
                if (onDismiss != null)
                  IcIconButton(
                    icon: 'x',
                    tooltip: 'Dismiss',
                    size: 22,
                    onPressed: onDismiss,
                  ),
              ],
            ),
            if (!isReady) IcProgressBar(value: isVerifying ? null : progress),
          ],
        ),
      ),
    );
  }
}
