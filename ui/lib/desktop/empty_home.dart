import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

/// The home is empty on purpose: wallpaper, dock and open windows. The one
/// affordance is a line to Ino; it opens the chat surface.
final class EmptyHome extends StatelessWidget {
  const EmptyHome({
    super.key,
    required this.onAsk,
    required this.onOpenApps,
    this.clock,
  });

  final ValueChanged<String> onAsk;
  final VoidCallback onOpenApps;
  final DateTime? clock;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return ColoredBox(
      color: c.surfacePage,
      child: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 460),
          child: Padding(
            padding: const EdgeInsets.all(24),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                Text(
                  _greeting(clock ?? DateTime.now()),
                  style: UiType.textStyle(13, color: c.textMuted),
                ),
                const SizedBox(height: 10),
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
    );
  }

  static String _greeting(DateTime now) => switch (now.hour) {
    < 5 => 'Still up',
    < 12 => 'Good morning',
    < 18 => 'Good afternoon',
    _ => 'Good evening',
  };
}
