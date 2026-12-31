import 'dart:async';

import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_status_pill.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_progress_bar.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';
import 'package:intochat_os_flutter_shell/theme/ic_app_tile.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Ensures a target ArtCraft studio WASM bundle is downloaded & cached on disk,
/// notifying listeners of progress updates and automatic completion.
final class ArtCraftInstallController {
  ArtCraftInstallController({
    required this.studioId,
    required this.client,
    required this.onChanged,
  }) : bundleReady = client == null,
       checking = client != null;

  final String studioId;
  final KernelClient? client;
  final VoidCallback onChanged;

  Timer? _pollTimer;
  bool checking;
  bool bundleReady;
  ArtCraftStudioStatus? status;
  bool _disposed = false;

  Future<void> start() async {
    final c = client;
    if (c == null || _disposed) return;
    checking = true;
    onChanged();
    try {
      var current = await c.getArtCraftStudioStatus(studioId);
      if (_disposed) return;
      if (current.installed) {
        status = current;
        checking = false;
        bundleReady = true;
        onChanged();
        return;
      }
      if (!current.isDownloading) {
        current = await c.installArtCraftStudio(studioId, background: true);
      }
      if (_disposed) return;
      status = current;
      checking = false;
      bundleReady = current.installed;
      onChanged();
      if (!current.installed) {
        _pollTimer?.cancel();
        _pollTimer = Timer.periodic(
          const Duration(milliseconds: 450),
          (_) => unawaited(_poll()),
        );
      }
    } catch (err) {
      if (_disposed) return;
      checking = false;
      status = ArtCraftStudioStatus(
        studioId: studioId,
        installed: false,
        state: 'error',
        error: err.toString(),
      );
      onChanged();
    }
  }

  Future<void> _poll() async {
    final c = client;
    if (c == null || _disposed || bundleReady) {
      _pollTimer?.cancel();
      return;
    }
    try {
      final current = await c.getArtCraftStudioStatus(studioId);
      if (_disposed) return;
      status = current;
      if (current.installed) {
        _pollTimer?.cancel();
        _pollTimer = null;
        bundleReady = true;
      } else if (!current.isDownloading && current.state == 'error') {
        _pollTimer?.cancel();
        _pollTimer = null;
      }
      onChanged();
    } catch (_) {}
  }

  void dispose() {
    _disposed = true;
    _pollTimer?.cancel();
    _pollTimer = null;
  }
}

/// Polished GitHub WASM studio provisioning screen rendered before launching
/// a not-yet-cached ArtCraft studio inside `WKWebView` / `WebView2`.
final class ArtCraftInstallStage extends StatelessWidget {
  const ArtCraftInstallStage({
    super.key,
    required this.studioId,
    required this.title,
    this.status,
    this.checking = false,
    required this.onRetry,
  });

  final String studioId;
  final String title;
  final ArtCraftStudioStatus? status;
  final bool checking;
  final VoidCallback onRetry;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final err = status?.error;
    final hasError = err != null && err.isNotEmpty;
    final isDownloading = checking || (status?.isDownloading == true);
    final rawProgress = status?.progress ?? 0.0;
    final progressValue = checking
        ? null
        : (rawProgress > 0.02 ? rawProgress.clamp(0.0, 1.0) : null);

    final pillLabel = hasError
        ? 'Install failed'
        : checking
        ? 'Checking local bundle…'
        : (status?.state == 'extracting'
              ? 'Extracting WASM bundle…'
              : 'Downloading from GitHub…');

    final pillTone = hasError ? IcStatusTone.fault : IcStatusTone.thinking;
    final subtitle = hasError
        ? err
        : (status?.message?.isNotEmpty == true
              ? status!.message!
              : 'Fetching the latest $title WebAssembly bundle from github.com/storytold/$studioId.');

    return ColoredBox(
      color: t.colors.canvas,
      child: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 440),
          child: Container(
            margin: EdgeInsets.all(t.space.p24),
            padding: EdgeInsets.all(t.space.p24),
            decoration: BoxDecoration(
              color: t.colors.surface,
              borderRadius: BorderRadius.circular(t.radii.card),
              border: Border.all(color: t.colors.borderSpecular),
              boxShadow: t.elevation.md,
            ),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: t.space.p16,
              children: [
                Row(
                  spacing: t.space.p12,
                  children: [
                    IcAppTile(
                      brandAsset: studioId == 'sculta'
                          ? 'assets/brands/artcraft/solidcraft.png'
                          : 'assets/brands/artcraft/$studioId.png',
                      icon: 'layers',
                      size: 44,
                    ),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        spacing: 4,
                        children: [
                          Text(title, style: t.type.h2),
                          Text(
                            'ArtCraft Creative Suite · Local WASM',
                            style: t.type.caption.copyWith(
                              color: t.colors.inkMuted,
                            ),
                          ),
                        ],
                      ),
                    ),
                    IcStatusPill(label: pillLabel, tone: pillTone),
                  ],
                ),
                Text(subtitle, style: t.type.bodyMuted),
                if (isDownloading)
                  IcProgressBar(
                    value: progressValue,
                    label: progressValue != null
                        ? '${(progressValue * 100).round()}%'
                        : 'Fetching…',
                    tone: IcStatusTone.accent,
                  ),
                if (hasError)
                  Row(
                    mainAxisAlignment: MainAxisAlignment.end,
                    children: [
                      IcButton(
                        label: 'Retry Download',
                        icon: 'refresh-cw',
                        tone: IcButtonTone.primary,
                        onPressed: onRetry,
                      ),
                    ],
                  ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
