import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/overlays/ic_shortcuts_overlay.dart';

/// Binds `Ctrl+Shift+/` and `⌘?` (`Meta+Shift+/`) to toggle the keyboard
/// shortcuts overlay while leaving `Ctrl+/` free for Command Center.
final class ShortcutsHotkeyScope extends StatelessWidget {
  const ShortcutsHotkeyScope({
    super.key,
    required this.onToggleShortcuts,
    required this.child,
  });

  final VoidCallback onToggleShortcuts;
  final Widget child;

  @override
  Widget build(BuildContext context) {
    return CallbackShortcuts(
      bindings: <ShortcutActivator, VoidCallback>{
        const SingleActivator(
          LogicalKeyboardKey.slash,
          control: true,
          shift: true,
        ): onToggleShortcuts,
        const SingleActivator(
          LogicalKeyboardKey.question,
          control: true,
          shift: true,
        ): onToggleShortcuts,
        const SingleActivator(LogicalKeyboardKey.question, control: true):
            onToggleShortcuts,
        const SingleActivator(
          LogicalKeyboardKey.slash,
          meta: true,
          shift: true,
        ): onToggleShortcuts,
        const SingleActivator(
          LogicalKeyboardKey.question,
          meta: true,
          shift: true,
        ): onToggleShortcuts,
        const SingleActivator(LogicalKeyboardKey.question, meta: true):
            onToggleShortcuts,
      },
      child: child,
    );
  }
}

Widget buildIntoChatShortcutsOverlay({
  required VoidCallback onClose,
  required VoidCallback onOpenDocs,
  required VoidCallback onReportIssue,
}) => IcShortcutsOverlay(
  onClose: onClose,
  onOpenDocs: onOpenDocs,
  onReportIssue: onReportIssue,
);
