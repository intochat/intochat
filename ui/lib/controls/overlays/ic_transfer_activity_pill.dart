import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_download_progress_row.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_progress_ring.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

@immutable
final class TransferActivityItem {
  const TransferActivityItem({
    required this.modelId,
    required this.displayName,
    required this.phase,
    this.bytesReceived = 0,
    this.totalBytes = 0,
    this.speedBytesPerSec = 0,
    this.etaSeconds,
    this.error,
  });

  final String modelId;
  final String displayName;
  final String phase;
  final int bytesReceived;
  final int totalBytes;
  final int speedBytesPerSec;
  final int? etaSeconds;
  final String? error;

  bool get isActive {
    final p = phase.toLowerCase();
    return p == 'downloading' || p == 'verifying' || p == 'queued';
  }
}

/// Compact shell top-bar activity pill with progress ring (FigCraft Page 21).
final class IcTransferActivityPill extends StatelessWidget {
  const IcTransferActivityPill({
    super.key,
    required this.transfers,
    required this.onTap,
  });

  final List<TransferActivityItem> transfers;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final active = [
      for (final x in transfers)
        if (x.isActive) x,
    ];
    if (active.isEmpty && transfers.isEmpty) {
      return const SizedBox.shrink();
    }

    final totalBytes = active.fold<int>(0, (s, e) => s + e.totalBytes);
    final rxBytes = active.fold<int>(0, (s, e) => s + e.bytesReceived);
    final pct = totalBytes > 0 ? ((rxBytes / totalBytes) * 100).round() : 100;
    final label = active.isNotEmpty
        ? '$pct% · ${active.length} active'
        : '${transfers.length} ready';

    return NakedButton(
      semanticLabel: 'shell/btn:transfer-activity',
      onPressed: onTap,
      builder: (_, state, _) => Container(
        padding: EdgeInsets.symmetric(
          horizontal: t.space.p10,
          vertical: t.space.p4,
        ),
        decoration: BoxDecoration(
          color: state.isHovered ? t.colors.overlayHover : t.colors.vellumPill,
          borderRadius: BorderRadius.circular(t.radii.pill),
          border: Border.all(color: t.colors.borderStrong),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          spacing: t.space.p6,
          children: [
            if (active.isNotEmpty)
              const IcProgressRing(size: 14)
            else
              IcIcon(name: 'check', size: 13, color: t.colors.done),
            Text(label, style: t.type.captionStrong),
          ],
        ),
      ),
    );
  }
}

/// Popover listing active and recent model downloads with Pause/Resume/Cancel.
final class IcTransferActivityPopover extends StatelessWidget {
  const IcTransferActivityPopover({
    super.key,
    required this.transfers,
    required this.onPause,
    required this.onResume,
    required this.onCancel,
    required this.onOpenAiSettings,
    required this.onClose,
  });

  final List<TransferActivityItem> transfers;
  final ValueChanged<String> onPause;
  final ValueChanged<String> onResume;
  final ValueChanged<String> onCancel;
  final VoidCallback onOpenAiSettings;
  final VoidCallback onClose;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      width: 420,
      constraints: const BoxConstraints(maxHeight: 380),
      padding: EdgeInsets.all(t.space.p12),
      decoration: BoxDecoration(
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.borderStrong),
        boxShadow: t.elevation.md,
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p8,
        children: [
          Row(
            spacing: t.space.p8,
            children: [
              Expanded(
                child: Text(
                  'Model Downloads & Hydration',
                  style: t.type.bodyStrong,
                ),
              ),
              IcIconButton(
                icon: 'x',
                tooltip: 'Close',
                size: 24,
                onPressed: onClose,
              ),
            ],
          ),
          if (transfers.isEmpty)
            Text(
              'No active model downloads.',
              style: t.type.caption.copyWith(color: t.colors.inkMuted),
            )
          else
            Flexible(
              child: SingleChildScrollView(
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  spacing: t.space.p6,
                  children: [
                    for (final item in transfers)
                      IcDownloadProgressRow(
                        modelId: item.modelId,
                        displayName: item.displayName,
                        phase: item.phase,
                        bytesReceived: item.bytesReceived,
                        totalBytes: item.totalBytes,
                        speedBytesPerSec: item.speedBytesPerSec,
                        etaSeconds: item.etaSeconds,
                        sha256Verified: item.phase.toLowerCase() == 'ready',
                        error: item.error,
                        onPause: () => onPause(item.modelId),
                        onResume: () => onResume(item.modelId),
                        onCancel: () => onCancel(item.modelId),
                      ),
                  ],
                ),
              ),
            ),
          IcButton(
            semanticsId: 'transfer-popover/btn:open-ai-settings',
            label: 'Manage Models in Settings…',
            icon: 'sliders',
            size: IcControlSize.sm,
            tone: IcButtonTone.secondary,
            onPressed: onOpenAiSettings,
          ),
        ],
      ),
    );
  }
}
