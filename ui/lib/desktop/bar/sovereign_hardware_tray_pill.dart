part of 'sovereign_control_center_popover.dart';

class SovereignHardwareTrayPill extends StatelessWidget {
  const SovereignHardwareTrayPill({
    super.key,
    required this.controller,
    required this.onTap,
    this.selected = false,
  });

  final SovereignHardwareController controller;
  final VoidCallback onTap;
  final bool selected;

  @override
  Widget build(BuildContext context) {
    return ListenableBuilder(
      listenable: controller,
      builder: (context, _) {
        final snap = controller.snapshot;
        if (!snap.available) {
          return const SizedBox.shrink();
        }
        final c = UiColors.of(context);
        final tokens = UiTokens.of(context);
        final type = UiType.of(context);
        return Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            if (snap.isEphemeralAmnesic) ...[
              Container(
                key: const ValueKey('os-bar-amnesic-ram-badge'),
                height: 26,
                padding: const EdgeInsets.symmetric(horizontal: 8),
                alignment: Alignment.center,
                decoration: BoxDecoration(
                  color: c.workingBg,
                  borderRadius: BorderRadius.circular(tokens.pill),
                  border: Border.all(color: c.working.withValues(alpha: 0.45)),
                ),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Icon(LucideIcons.shieldAlert, size: 13, color: c.working),
                    const SizedBox(width: 4),
                    Text(
                      'AMNESIC RAM · USB-Yank Armed',
                      style: type.metaStrong.copyWith(
                        fontWeight: FontWeight.w700,
                        color: c.textStrong,
                      ),
                    ),
                  ],
                ),
              ),
              const SizedBox(width: 6),
            ] else if (snap.isPortablePocketOs) ...[
              Container(
                key: const ValueKey('os-bar-portable-pocket-badge'),
                height: 26,
                padding: const EdgeInsets.symmetric(horizontal: 8),
                alignment: Alignment.center,
                decoration: BoxDecoration(
                  color: c.accentTint,
                  borderRadius: BorderRadius.circular(tokens.pill),
                  border: Border.all(color: c.borderHairline),
                ),
                child: Text(
                  'PORTABLE POCKET OS',
                  style: type.metaStrong.copyWith(
                    fontWeight: FontWeight.w700,
                    color: c.accent,
                  ),
                ),
              ),
              const SizedBox(width: 6),
            ],
            Material(
              type: MaterialType.transparency,
              child: InkWell(
                key: const ValueKey('os-bar-sovereign-hardware'),
                borderRadius: BorderRadius.circular(tokens.sm),
                onTap: onTap,
                child: Container(
                  height: tokens.osBarBtnHeight,
                  padding: const EdgeInsets.symmetric(horizontal: 10),
                  decoration: BoxDecoration(
                    color: selected ? c.accentTint : UiColors.transparent,
                    borderRadius: BorderRadius.circular(tokens.sm),
                  ),
                  child: Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      if (snap.hasPrivacySensorActive) ...[
                        Container(
                          key: const ValueKey('os-bar-privacy-sensor-dot'),
                          width: 8,
                          height: 8,
                          decoration: BoxDecoration(
                            color: c.done,
                            shape: BoxShape.circle,
                          ),
                        ),
                        const SizedBox(width: 6),
                      ],
                      Icon(
                        snap.wifiSsid != null && snap.wifiSsid!.isNotEmpty
                            ? LucideIcons.wifi
                            : LucideIcons.wifiOff,
                        size: 16,
                        color: c.textBody,
                      ),
                      const SizedBox(width: 6),
                      Icon(
                        snap.muted || snap.volumePercent == 0
                            ? LucideIcons.volumeX
                            : LucideIcons.volume2,
                        size: 16,
                        color: c.textBody,
                      ),
                      if (snap.hasBattery && snap.batteryPercent != null) ...[
                        const SizedBox(width: 6),
                        Icon(
                          snap.isCharging || snap.onAcPower
                              ? LucideIcons.batteryCharging
                              : LucideIcons.battery,
                          size: 16,
                          color: c.textBody,
                        ),
                        const SizedBox(width: 4),
                        Text(
                          '${snap.batteryPercent}%',
                          style: type.metaStrong.copyWith(color: c.textBody),
                        ),
                      ],
                      const SizedBox(width: 6),
                      Tooltip(
                        message: snap.gpuSleepingD3Cold
                            ? 'RTX dGPU sleeping (D3cold 0W)'
                            : 'Local GPU ready',
                        child: Container(
                          key: const ValueKey('os-bar-gpu-d3cold-dot'),
                          width: 7,
                          height: 7,
                          decoration: BoxDecoration(
                            color: snap.gpuSleepingD3Cold ? c.done : c.working,
                            shape: BoxShape.circle,
                          ),
                        ),
                      ),
                    ],
                  ),
                ),
              ),
            ),
          ],
        );
      },
    );
  }
}

