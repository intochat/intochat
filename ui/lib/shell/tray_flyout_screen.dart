import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';

/// Borderless System Tray Quick Launch Flyout window driven by live desktop
/// projection tiles from Kernel.
final class TrayFlyoutScreen extends StatelessWidget {
  const TrayFlyoutScreen({
    super.key,
    required this.onLaunchApp,
    required this.onOpenSettings,
    required this.onQuit,
    required this.onDismiss,
    this.onOpenHelp,
    this.apps = const [],
  });

  final ValueChanged<String> onLaunchApp;
  final VoidCallback onOpenSettings;
  final VoidCallback onQuit;
  final VoidCallback onDismiss;
  final VoidCallback? onOpenHelp;
  final List<DesktopAppTile> apps;

  @override
  Widget build(BuildContext context) {
    final tiles = [
      for (final a in apps.take(8))
        IcQuickLaunchTile(
          id: '/open ${a.id}',
          label: a.title.split(' ').first,
          icon: a.icon ?? 'sparkles',
          brandAsset: 'assets/icons/svg/${a.id}.svg',
        ),
    ];

    return Focus(
      autofocus: true,
      onKeyEvent: (_, event) {
        if (event is KeyDownEvent &&
            event.logicalKey == LogicalKeyboardKey.escape) {
          onDismiss();
          return KeyEventResult.handled;
        }
        return KeyEventResult.ignored;
      },
      child: Center(
        child: IcSystemTrayFlyout(
          tiles: tiles,
          title: 'IntoChat OS',
          statusLabel: 'IntoChat Auto',
          width: 332,
          onLaunch: onLaunchApp,
          onOpenHelp: onOpenHelp,
          onOpenSettings: onOpenSettings,
          onQuit: onQuit,
        ),
      ),
    );
  }
}
