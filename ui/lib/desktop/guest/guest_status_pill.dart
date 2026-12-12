import 'dart:ui';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

export 'download_app_modal.dart';

/// Formats the remaining lifetime for a Day-0 guest brain status pill.
/// Falls back to `24h` when no explicit duration is provided.
String formatGuestRemaining(Duration? remaining) {
  if (remaining == null) return '24h';
  if (remaining <= Duration.zero) return 'Expiring';
  final totalMinutes = remaining.inMinutes;
  if (totalMinutes < 60) {
    return '${totalMinutes.clamp(1, 59)}m';
  }
  final hours = remaining.inHours;
  final minutes = totalMinutes % 60;
  if (minutes == 0 || hours >= 24) {
    return '${hours}h';
  }
  return '${hours}h ${minutes}m';
}


/// Compact guest status chip (TTL + `Save My Brain`) shown while the active
/// session runs on an ephemeral/guest brain. The desktop docks it into the OS
/// bar's status tray; app downloads live in the account menu
/// ([showDownloadAppsDialog]), never on this chip.
class GuestStatusPill extends StatelessWidget {
  const GuestStatusPill({super.key, this.remaining, this.onSaveBrain});

  final Duration? remaining;
  final VoidCallback? onSaveBrain;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final ttlLabel = formatGuestRemaining(remaining);
    final statusText = 'Guest Brain · Temp RAM · $ttlLabel';

    final pillRadius = BorderRadius.circular(20);

    final content = Container(
      key: const ValueKey('guest-status-pill'),
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
      decoration: BoxDecoration(
        color: c.chrome,
        borderRadius: pillRadius,
        border: Border.all(
          color: c.isGlass ? c.specularBorder : c.chromeBorder,
        ),
        boxShadow: UiShadows.md(c),
      ),
      child: Wrap(
        alignment: WrapAlignment.center,
        crossAxisAlignment: WrapCrossAlignment.center,
        spacing: 8,
        runSpacing: 6,
        children: [
          Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Container(
                width: 22,
                height: 22,
                decoration: BoxDecoration(
                  color: c.workingBg,
                  shape: BoxShape.circle,
                ),
                alignment: Alignment.center,
                child: Icon(LucideIcons.zap, size: 12, color: c.working),
              ),
              const SizedBox(width: 7),
              Flexible(
                child: Text(
                  statusText,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    12,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                    tnum: true,
                  ),
                ),
              ),
            ],
          ),
          Wrap(
            alignment: WrapAlignment.center,
            crossAxisAlignment: WrapCrossAlignment.center,
            spacing: 6,
            runSpacing: 6,
            children: [
              GuestPillActionButton(
                key: const ValueKey('guest-pill-save-brain'),
                label: 'Save My Brain →',
                primary: true,
                onTap: onSaveBrain,
              ),
            ],
          ),
        ],
      ),
    );

    if (c.blurSigma > 0) {
      return RepaintBoundary(
        child: ClipRRect(
          borderRadius: pillRadius,
          child: BackdropFilter(
            filter: ImageFilter.blur(sigmaX: c.blurSigma, sigmaY: c.blurSigma),
            child: content,
          ),
        ),
      );
    }

    return RepaintBoundary(child: content);
  }
}

class GuestPillActionButton extends StatefulWidget {
  const GuestPillActionButton({
    super.key,
    required this.label,
    required this.primary,
    required this.onTap,
  });

  final String label;
  final bool primary;
  final VoidCallback? onTap;

  @override
  State<GuestPillActionButton> createState() => GuestPillActionButtonState();
}

class GuestPillActionButtonState extends State<GuestPillActionButton> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final bg = widget.primary
        ? (_hover ? c.accentHover : c.accent)
        : (_hover ? c.barHoverOverlay : c.surfaceSunk);
    final fg = widget.primary ? c.onAccent : c.textStrong;

    return Semantics(
      button: true,
      label: widget.label,
      child: MouseRegion(
        cursor: widget.onTap != null
            ? SystemMouseCursors.click
            : SystemMouseCursors.basic,
        onEnter: (_) => setState(() => _hover = true),
        onExit: (_) => setState(() => _hover = false),
        child: GestureDetector(
          behavior: HitTestBehavior.opaque,
          onTap: widget.onTap,
          child: AnimatedContainer(
            duration: UiTokens.of(context).fast,
            padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
            decoration: BoxDecoration(
              color: bg,
              borderRadius: BorderRadius.circular(UiTokens.of(context).pill),
              border: widget.primary
                  ? null
                  : Border.all(color: c.borderHairline),
            ),
            child: Text(
              widget.label,
              style: UiType.textStyle(11.5, weight: FontWeight.w600, color: fg),
            ),
          ),
        ),
      ),
    );
  }
}


/// The guest status chip for shells without an OS bar (Compact, Medium and
/// non-desktop roots): docked at the bottom edge, clear of window title bars.
class GuestChromeOverlay extends StatelessWidget {
  const GuestChromeOverlay({
    super.key,
    required this.showPill,
    this.remaining,
    this.onSaveBrain,
    this.useSafeArea = false,
  });

  final bool showPill;
  final Duration? remaining;
  final VoidCallback? onSaveBrain;
  final bool useSafeArea;

  @override
  Widget build(BuildContext context) {
    if (!showPill) {
      return const SizedBox.shrink();
    }
    final pill = Align(
      alignment: Alignment.bottomCenter,
      child: GuestStatusPill(remaining: remaining, onSaveBrain: onSaveBrain),
    );
    return Stack(
      clipBehavior: Clip.none,
      children: [
        Positioned(
          bottom: 10,
          left: 16,
          right: 16,
          child: useSafeArea ? SafeArea(top: false, child: pill) : pill,
        ),
      ],
    );
  }
}
