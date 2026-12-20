part of 'desktop_adaptive_shell.dart';

extension _DesktopAdaptiveShellViews on DesktopAdaptiveShell {
  Widget _buildCompactShell(BuildContext context, UiColors c) {
    final controller = UiThemeSeedsController.maybeOf(context);
    final compactSeeds = (controller?.seeds ?? UiThemeSeeds.warmPaper).copyWith(
      density: UiDensity.spacious,
    );

    return UiSeedThemeScope(
      key: const ValueKey('adaptive-compact-theme-scope'),
      seeds: compactSeeds,
      child: Builder(
        builder: (compactCtx) => Theme(
          data: Theme.of(compactCtx).copyWith(
            materialTapTargetSize: MaterialTapTargetSize.padded,
            visualDensity: VisualDensity.standard,
          ),
          child: DecoratedBox(
            key: const ValueKey('adaptive-shell-compact'),
            decoration: BoxDecoration(color: c.desktopTone(desktopTone)),
            child: Column(
              children: [
                if (sovereignHardware case final SovereignHardwareController hw)
                  _SovereignPhoneStatusBar(controller: hw),
                Expanded(
                  child: Stack(
                    children: [
                      Positioned.fill(
                        child: _buildSinglePaneContent(
                          context: compactCtx,
                          onOpenApps: () => onSelectPlace(CompactPlace.apps),
                        ),
                      ),
                      if (place != CompactPlace.today &&
                          topWindow?.appId != 'ino')
                        Positioned(
                          right: 12,
                          bottom: 12,
                          child: LivingMascot(
                            state: presenceState ?? PresenceState.idle,
                            size: 48,
                            semanticsId: 'compact:ino-orb',
                            onTap: () {
                              onClearOverlays();
                              onLaunchApp('ino');
                            },
                          ),
                        ),
                      Positioned.fill(
                        child: DesktopChromeOverlayHost(
                          guestChrome: guestChrome,
                        ),
                      ),
                    ],
                  ),
                ),
                ConstrainedBox(
                  constraints: const BoxConstraints(
                    minHeight: DesktopAdaptiveShell.kCompactTouchTargetMin,
                  ),
                  child: UiAdaptiveNavBar(
                    compactBreakpoint: kDesktopCompactBreakpoint,
                    semanticsId: 'desktop-adaptive-nav',
                    items: _buildAdaptiveNavItems(),
                    selectedIndex: _adaptiveSelectedIndex,
                    onSelected: (index) {
                      switch (index) {
                        case 0:
                          onClearOverlays();
                          onSelectPlace(CompactPlace.today);
                        case 1:
                          onClearOverlays();
                          onSelectPlace(CompactPlace.chat);
                          onLaunchApp('ino');
                        case 2:
                          onClearOverlays();
                          onSelectPlace(CompactPlace.apps);
                        case 3:
                          onClearOverlays();
                          onSelectPlace(CompactPlace.you);
                          onLaunchApp('settings');
                      }
                    },
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }

  Widget _buildMediumShell(BuildContext context, UiColors c) {
    return DecoratedBox(
      key: const ValueKey('adaptive-shell-medium'),
      decoration: BoxDecoration(color: c.desktopTone(desktopTone)),
      child: Row(
        children: [
          UiAdaptiveNavBar(
            compactBreakpoint: kDesktopCompactBreakpoint,
            semanticsId: 'desktop-adaptive-nav',
            items: _buildAdaptiveNavItems(),
            selectedIndex: _adaptiveSelectedIndex,
            onSelected: (index) {
              switch (index) {
                case 0:
                  onClearOverlays();
                  onSelectPlace(CompactPlace.today);
                case 1:
                  onClearOverlays();
                  onSelectPlace(CompactPlace.chat);
                  onLaunchApp('ino');
                case 2:
                  onClearOverlays();
                  onSelectPlace(CompactPlace.active);
                case 3:
                  onClearOverlays();
                  onSelectPlace(CompactPlace.apps);
                case 4:
                  onClearOverlays();
                  onSelectPlace(CompactPlace.you);
              }
            },
          ),
          Expanded(
            child: Stack(
              children: [
                Positioned.fill(
                  child: _buildSinglePaneContent(
                    context: context,
                    onOpenApps: () => onSelectPlace(CompactPlace.apps),
                  ),
                ),
                Positioned.fill(
                  child: DesktopChromeOverlayHost(
                    presenceLayer: presenceLayer,
                    allAppsOpen: allAppsOpen,
                    launcherApps: launcherApps,
                    onCloseAllApps: () => onSetAllAppsOpen(false),
                    onLaunchApp: (appId) {
                      onSetAllAppsOpen(false);
                      onLaunchApp(appId);
                    },
                    guestChrome: guestChrome,
                  ),
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }
}

class _SovereignPhoneStatusBar extends StatelessWidget {
  const _SovereignPhoneStatusBar({required this.controller});

  final SovereignHardwareController controller;

  @override
  Widget build(BuildContext context) {
    return ListenableBuilder(
      listenable: controller,
      builder: (context, _) {
        final snap = controller.snapshot;
        if (!snap.available) return const SizedBox.shrink();
        final c = UiColors.of(context);
        final tokens = UiTokens.of(context);
        return SafeArea(
          bottom: false,
          child: Container(
            key: const ValueKey('sovereign-phone-status-bar'),
            height: 28,
            padding: const EdgeInsets.symmetric(horizontal: 12),
            decoration: BoxDecoration(
              color: c.surfaceCard,
              border: Border(bottom: BorderSide(color: c.borderHairline)),
            ),
            child: Row(
              children: [
                Container(
                  key: const ValueKey('sovereign-phone-compute-tier-pill'),
                  padding: const EdgeInsets.symmetric(
                    horizontal: 8,
                    vertical: 2,
                  ),
                  decoration: BoxDecoration(
                    color: c.accentTint,
                    borderRadius: BorderRadius.circular(tokens.pill),
                  ),
                  child: Text(
                    snap.computeTierBadgeLabel,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      11.5,
                      weight: FontWeight.w700,
                      color: c.accent,
                    ),
                  ),
                ),
                const Spacer(),
                if (snap.hasPrivacySensorActive) ...[
                  Container(
                    key: const ValueKey('sovereign-phone-privacy-dot'),
                    width: 8,
                    height: 8,
                    decoration: BoxDecoration(
                      color: c.done,
                      shape: BoxShape.circle,
                    ),
                  ),
                  const SizedBox(width: 6),
                ],
                if (snap.airplaneMode)
                  Icon(LucideIcons.plane, size: 13, color: c.textBody)
                else if (snap.cellularRadioTech != null &&
                    snap.cellularRadioTech!.isNotEmpty) ...[
                  Text(
                    snap.cellularRadioTech!,
                    key: const ValueKey('sovereign-phone-cellular-label'),
                    style: UiType.textStyle(
                      11.5,
                      weight: FontWeight.w700,
                      color: c.textBody,
                    ),
                  ),
                  const SizedBox(width: 6),
                ],
                Icon(
                  snap.wifiSsid != null && snap.wifiSsid!.isNotEmpty
                      ? LucideIcons.wifi
                      : LucideIcons.wifiOff,
                  size: 13,
                  color: c.textBody,
                ),
                if (snap.batteryPercent != null) ...[
                  const SizedBox(width: 6),
                  Text(
                    '${snap.batteryPercent}%',
                    style: UiType.textStyle(
                      11.5,
                      weight: FontWeight.w600,
                      color: c.textBody,
                      tnum: true,
                    ),
                  ),
                ],
              ],
            ),
          ),
        );
      },
    );
  }
}
