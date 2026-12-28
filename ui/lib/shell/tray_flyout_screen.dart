import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/shell/console_catalog.dart';

/// Borderless System Tray Quick Launch Flyout window (FigCraft Page 11 / 07b).
final class TrayFlyoutScreen extends StatelessWidget {
  const TrayFlyoutScreen({
    super.key,
    required this.onLaunchApp,
    required this.onOpenSettings,
    required this.onQuit,
    required this.onDismiss,
  });

  final ValueChanged<String> onLaunchApp;
  final VoidCallback onOpenSettings;
  final VoidCallback onQuit;
  final VoidCallback onDismiss;

  @override
  Widget build(BuildContext context) {
    final tiles = [
      for (final a
          in kConsoleQuickActions.where((x) => x.group == 'App').take(8))
        IcQuickLaunchTile(
          id: a.command,
          label: a.label.split(' ').first,
          icon: a.icon,
          brandAsset: a.brandAsset,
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
          onOpenSettings: onOpenSettings,
          onQuit: onQuit,
        ),
      ),
    );
  }
}
