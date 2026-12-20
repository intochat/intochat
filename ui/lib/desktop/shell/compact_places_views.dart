part of 'compact_places.dart';

final class CompactYouPage extends StatelessWidget {
  const CompactYouPage({
    super.key,
    required this.profileMenu,
    required this.onOpenSettings,
    required this.onOpenTheme,
    required this.onOpenApps,
    required this.onOpenPalette,
    required this.onOpenChat,
    this.sovereignHardware,
  });

  final Widget? profileMenu;
  final VoidCallback onOpenSettings;
  final VoidCallback onOpenTheme;
  final VoidCallback onOpenApps;
  final VoidCallback onOpenPalette;
  final VoidCallback onOpenChat;
  final SovereignHardwareController? sovereignHardware;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return _Page(
      title: 'You',
      subtitle: 'Profile, settings and the shape of the OS',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          if (profileMenu != null)
            Padding(
              padding: const EdgeInsets.only(bottom: 12),
              child: Align(alignment: Alignment.centerLeft, child: profileMenu),
            ),
          if (sovereignHardware case final SovereignHardwareController hw)
            ListenableBuilder(
              listenable: hw,
              builder: (context, _) {
                if (!hw.isAvailable) return const SizedBox.shrink();
                final snap = hw.snapshot;
                return Padding(
                  padding: const EdgeInsets.only(bottom: 12),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      Container(
                        key: const ValueKey('compact-you-phone-radio-card'),
                        padding: const EdgeInsets.all(12),
                        margin: const EdgeInsets.only(bottom: 10),
                        decoration: BoxDecoration(
                          color: c.surfaceCard,
                          borderRadius: BorderRadius.circular(14),
                          border: Border.all(color: c.borderHairline),
                        ),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.stretch,
                          children: [
                            Row(
                              children: [
                                Icon(
                                  LucideIcons.shieldCheck,
                                  size: 15,
                                  color: c.accent,
                                ),
                                const SizedBox(width: 8),
                                Expanded(
                                  child: Text(
                                    'Compute · ${snap.computeTierBadgeLabel}',
                                    key: const ValueKey(
                                      'compact-you-compute-tier-label',
                                    ),
                                    style: UiType.textStyle(
                                      12.5,
                                      weight: FontWeight.w700,
                                      color: c.textStrong,
                                    ),
                                  ),
                                ),
                              ],
                            ),
                            const SizedBox(height: 8),
                            Wrap(
                              spacing: 8,
                              runSpacing: 8,
                              children: [
                                FilterChip(
                                  key: const ValueKey(
                                    'compact-you-airplane-toggle',
                                  ),
                                  label: const Text('Airplane Mode'),
                                  selected: snap.airplaneMode,
                                  onSelected: hw.setAirplaneMode,
                                ),
                                FilterChip(
                                  key: const ValueKey('compact-you-5g-toggle'),
                                  label: Text(
                                    snap.cellularRadioTech ?? '5G Cellular',
                                  ),
                                  selected:
                                      !snap.airplaneMode &&
                                      snap.cellularDataConnected,
                                  onSelected: snap.airplaneMode
                                      ? null
                                      : hw.setCellularData,
                                ),
                              ],
                            ),
                          ],
                        ),
                      ),
                      Container(
                        key: const ValueKey(
                          'compact-you-sovereign-hardware-card',
                        ),
                        padding: const EdgeInsets.all(8),
                        decoration: BoxDecoration(
                          color: c.surfaceCard,
                          borderRadius: BorderRadius.circular(14),
                          border: Border.all(color: c.borderHairline),
                        ),
                        child: SovereignControlCenterPopover(
                          controller: hw,
                          onClose: () {},
                          onOpenSettings: onOpenSettings,
                        ),
                      ),
                    ],
                  ),
                );
              },
            ),
          _Row(
            icon: LucideIcons.settings,
            title: 'Settings',
            detail: 'Models, connections, keys and workspace',
            onTap: onOpenSettings,
          ),
          _Row(
            icon: LucideIcons.slidersHorizontal,
            title: 'Appearance',
            detail: 'Theme, colour, size and motion',
            onTap: onOpenTheme,
          ),
          _Row(
            icon: LucideIcons.layoutGrid,
            title: 'All apps',
            detail: 'Install and open workspace surfaces',
            onTap: onOpenApps,
          ),
          _Row(
            icon: LucideIcons.command,
            title: 'Command palette',
            detail: 'Search, ask Ino or jump to a surface',
            onTap: onOpenPalette,
          ),
          const SizedBox(height: 10),
          Container(
            padding: const EdgeInsets.all(14),
            decoration: BoxDecoration(
              color: c.surfaceCard,
              borderRadius: BorderRadius.circular(14),
              border: Border.all(color: c.borderHairline),
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Row(
                  children: [
                    const UiTag(
                      'Ino',
                      tone: UiNodeTone.done,
                      icon: LucideIcons.sparkles,
                    ),
                    const SizedBox(width: 8),
                    Expanded(
                      child: Text(
                        'A collaborative OS for people and agents.',
                        style: UiType.textStyle(11.5, color: c.textMuted),
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 10),
                UiMixButton.preset(
                  label: 'Talk to Ino',
                  style: UiMixButtonStyle.primary,
                  iconData: LucideIcons.messageSquare,
                  fullWidth: true,
                  onPressed: onOpenChat,
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }
}

