import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_progress_bar.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// 6-state model download & verification row (Queued, Downloading, Verifying,
/// Paused, Ready · SHA-256 Verified, Failed · Retry) for Settings -> AI & Providers.
final class IcDownloadProgressRow extends StatelessWidget {
  const IcDownloadProgressRow({
    super.key,
    required this.modelId,
    required this.displayName,
    required this.phase,
    this.bytesReceived = 0,
    this.totalBytes = 0,
    this.speedBytesPerSec = 0,
    this.etaSeconds,
    this.licenseBadge,
    this.sha256Verified = false,
    this.error,
    this.onInstall,
    this.onPause,
    this.onResume,
    this.onCancel,
  });

  final String modelId;
  final String displayName;
  final String phase;
  final int bytesReceived;
  final int totalBytes;
  final int speedBytesPerSec;
  final int? etaSeconds;
  final String? licenseBadge;
  final bool sha256Verified;
  final String? error;
  final VoidCallback? onInstall;
  final VoidCallback? onPause;
  final VoidCallback? onResume;
  final VoidCallback? onCancel;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final norm = phase.trim().toLowerCase();
    final isQueued = norm == 'queued';
    final isDownloading = norm == 'downloading';
    final isVerifying = norm == 'verifying';
    final isPaused = norm == 'paused';
    final isReady = norm == 'ready';
    final isFailed = norm == 'failed';

    final ratio = totalBytes > 0
        ? (bytesReceived / totalBytes).clamp(0.0, 1.0)
        : (isReady ? 1.0 : 0.0);
    final pct = (ratio * 100).round();

    final statusLabel = switch (norm) {
      'ready' => sha256Verified ? 'Ready · SHA-256 Verified' : 'Ready',
      'queued' => 'Starting…',
      'downloading' => _formatActiveStatus(pct),
      'verifying' => 'Verifying SHA-256…',
      'paused' => 'Paused · $pct%',
      'failed' =>
        error != null && error!.isNotEmpty ? 'Failed · $error' : 'Failed',
      'cancelled' => 'Cancelled',
      _ => _formatBytes(totalBytes),
    };
    final statusTone = switch (norm) {
      'ready' => IcStatusTone.done,
      'queued' || 'downloading' || 'verifying' => IcStatusTone.thinking,
      'failed' => IcStatusTone.fault,
      _ => IcStatusTone.neutral,
    };

    return Container(
      padding: EdgeInsets.all(t.space.p10),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.button),
        border: Border.all(
          color: isFailed
              ? t.colors.fault
              : (isDownloading || isVerifying)
              ? t.colors.accent.withValues(alpha: 0.45)
              : t.colors.border,
        ),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p6,
        children: [
          Row(
            spacing: t.space.p8,
            children: [
              Expanded(
                child: Wrap(
                  spacing: t.space.p6,
                  runSpacing: t.space.p4,
                  crossAxisAlignment: WrapCrossAlignment.center,
                  children: [
                    Text(
                      displayName,
                      style: t.type.bodyStrong.copyWith(fontSize: 12.5),
                    ),
                    if (licenseBadge != null && licenseBadge!.isNotEmpty)
                      IcBadge(label: licenseBadge!, tone: IcStatusTone.neutral),
                    IcBadge(label: statusLabel, tone: statusTone),
                  ],
                ),
              ),
              Wrap(
                spacing: t.space.p6,
                runSpacing: t.space.p4,
                children: [
                  if (isDownloading && onPause != null)
                    IcButton(
                      semanticsId: 'btn:pause:$modelId',
                      label: 'Pause',
                      icon: 'pause',
                      size: IcControlSize.sm,
                      tone: IcButtonTone.secondary,
                      onPressed: onPause,
                    ),
                  if ((isPaused || isFailed) && onResume != null)
                    IcButton(
                      semanticsId: 'btn:resume:$modelId',
                      label: isFailed ? 'Retry' : 'Resume',
                      icon: 'play',
                      size: IcControlSize.sm,
                      tone: IcButtonTone.primary,
                      onPressed: onResume,
                    ),
                  if (!isQueued &&
                      !isDownloading &&
                      !isVerifying &&
                      !isPaused &&
                      !isReady &&
                      !isFailed &&
                      onInstall != null)
                    IcButton(
                      semanticsId: 'btn:install:$modelId',
                      label: 'Install',
                      icon: 'download',
                      size: IcControlSize.sm,
                      tone: IcButtonTone.secondary,
                      onPressed: onInstall,
                    ),
                  if ((isQueued || isDownloading || isPaused || isReady) &&
                      onCancel != null)
                    IcButton(
                      semanticsId: 'btn:cancel:$modelId',
                      label: isReady ? 'Remove' : 'Cancel',
                      icon: isReady ? 'trash-2' : 'x',
                      size: IcControlSize.sm,
                      tone: IcButtonTone.ghost,
                      onPressed: onCancel,
                    ),
                ],
              ),
            ],
          ),
          if (isQueued || isDownloading || isVerifying || isPaused)
            IcProgressBar(value: (isQueued || isVerifying) ? null : ratio),
        ],
      ),
    );
  }

  String _formatActiveStatus(int pct) {
    final speedMb = speedBytesPerSec / (1024 * 1024);
    final parts = <String>['$pct%'];
    if (speedMb >= 0.1) {
      parts.add('${speedMb.toStringAsFixed(1)} MB/s');
    }
    if (etaSeconds != null && etaSeconds! > 0) {
      parts.add('${etaSeconds}s');
    }
    return parts.join(' · ');
  }

  static String _formatBytes(int bytes) {
    if (bytes <= 0) return 'Available';
    final gb = bytes / (1024 * 1024 * 1024);
    if (gb >= 1.0) return '${gb.toStringAsFixed(1)} GB';
    final mb = bytes / (1024 * 1024);
    return '${mb.toStringAsFixed(0)} MB';
  }
}
