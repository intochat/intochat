import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../launcher/desktop_brain_topology.dart';

/// The home is empty on purpose: interactive 3D brain backdrop on the chosen
/// desktop tone, `"Press [/] to search or ask anything"`, and one line to Ino.
final class EmptyHome extends StatelessWidget {
  const EmptyHome({
    super.key,
    required this.onAsk,
    required this.onOpenApps,
    this.onTogglePalette,
    this.apps = const [],
    this.openAppIds = const {},
    this.workingAppIds = const {},
    this.desktopTone = DesktopTone.cream,
    this.clock,
  });

  final ValueChanged<String> onAsk;
  final VoidCallback onOpenApps;
  final VoidCallback? onTogglePalette;
  final List<SmartAppTileSpec> apps;
  final Set<String> openAppIds;
  final Set<String> workingAppIds;
  final DesktopTone desktopTone;
  final DateTime? clock;

  bool get _isDarkTone =>
      desktopTone == DesktopTone.ink || desktopTone == DesktopTone.peat;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final liftText = _isDarkTone && !c.isDark;
    final hintMuted = liftText ? c.onInk.withValues(alpha: 0.78) : c.textMuted;
    final keyCapText = liftText ? c.onInk : c.textStrong;
    final keyCapBorder = liftText
        ? c.onInk.withValues(alpha: 0.35)
        : c.borderInput;

    final topology = apps.isNotEmpty
        ? desktopBrainTopology(apps, open: openAppIds, working: workingAppIds)
        : null;

    return ColoredBox(
      color: c.desktopTone(desktopTone),
      child: Stack(
        fit: StackFit.expand,
        children: [
          if (topology != null)
            Positioned.fill(
              child: WholeBrainScene(
                key: const ValueKey('empty-home-brain-backdrop'),
                initialSnapshot: BrainVizSnapshot.fromLegacyTopology(
                  nodes: topology.nodes,
                  synapses: topology.synapses,
                ),
                compact: true,
                showTimeline: false,
                showHud: false,
                showInspector: false,
                interactive: true,
                ambientOpacity: 0.72,
              ),
            ),
          Center(
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 460),
              child: Padding(
                padding: const EdgeInsets.all(24),
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    const UiLottie(
                      asset: 'assets/lottie/empty_brain.json',
                      width: 68,
                      height: 68,
                      fallbackIcon: 'brain-circuit',
                      semanticsLabel: 'DigitalBrain ambient crest',
                    ),
                    const SizedBox(height: 10),
                    Text(
                      _greeting(clock ?? DateTime.now()),
                      style: UiType.textStyle(13, color: hintMuted),
                    ),
                    const SizedBox(height: 8),
                    GestureDetector(
                      key: const ValueKey('home-shortcut-hint'),
                      behavior: HitTestBehavior.opaque,
                      onTap: onTogglePalette,
                      child: MouseRegion(
                        cursor: onTogglePalette != null
                            ? SystemMouseCursors.click
                            : SystemMouseCursors.basic,
                        child: Wrap(
                          alignment: WrapAlignment.center,
                          crossAxisAlignment: WrapCrossAlignment.center,
                          spacing: 6,
                          runSpacing: 4,
                          children: [
                            Text(
                              'Press',
                              style: UiType.textStyle(15, color: hintMuted),
                            ),
                            Container(
                              constraints: const BoxConstraints(
                                minWidth: 24,
                                minHeight: 24,
                              ),
                              padding: const EdgeInsets.symmetric(
                                horizontal: 7,
                                vertical: 2,
                              ),
                              decoration: BoxDecoration(
                                color: liftText
                                    ? c.onInk.withValues(alpha: 0.08)
                                    : c.surfaceCard.withValues(alpha: 0.85),
                                borderRadius: BorderRadius.circular(tokens.xs),
                                border: Border.all(color: keyCapBorder),
                              ),
                              child: Center(
                                widthFactor: 1,
                                heightFactor: 1,
                                child: Text(
                                  '/',
                                  style: UiType.textStyle(
                                    14,
                                    weight: FontWeight.w600,
                                    color: keyCapText,
                                    tnum: true,
                                  ),
                                ),
                              ),
                            ),
                            Text(
                              'to search or ask anything',
                              style: UiType.textStyle(15, color: hintMuted),
                            ),
                          ],
                        ),
                      ),
                    ),
                    const SizedBox(height: 14),
                    UiMixField(
                      fieldKey: const Key('home:ask'),
                      label: 'Ask Ino',
                      placeholder: 'Open an app, a file or a conversation…',
                      leadingIcon: 'command',
                      suffix: const Padding(
                        padding: EdgeInsets.only(right: 6),
                        child: UiKeyCap.flat('⌘K'),
                      ),
                      onSubmitted: onAsk,
                    ),
                    const SizedBox(height: 14),
                    UiMixButton.preset(
                      label: 'All apps',
                      style: UiMixButtonStyle.ghost,
                      iconData: LucideIcons.layoutGrid,
                      compact: true,
                      onPressed: onOpenApps,
                    ),
                  ],
                ),
              ),
            ),
          ),
        ],
      ),
    );
  }

  static String _greeting(DateTime now) => switch (now.hour) {
    < 5 => 'Still up',
    < 12 => 'Good morning',
    < 18 => 'Good afternoon',
    _ => 'Good evening',
  };
}
