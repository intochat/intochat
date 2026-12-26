import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import 'ic_theme.dart';

final class IcIcon extends StatelessWidget {
  const IcIcon({
    super.key,
    required this.name,
    this.size = 16,
    this.color,
  });

  final String name;
  final double size;
  final Color? color;

  static IconData resolve(String raw) => switch (raw.trim().toLowerCase()) {
    'sliders' || 'settings' => LucideIcons.slidersHorizontal,
    'sparkles' || 'ai' => LucideIcons.sparkles,
    'plug' || 'link' || 'connections' => LucideIcons.plug,
    'palette' || 'appearance' => LucideIcons.palette,
    'messages-square' || 'chat' || 'ino' => LucideIcons.messageSquare,
    'store' || 'marketplace' || 'package' => LucideIcons.store,
    'table' || 'gridcraft' || 'spreadsheet' => LucideIcons.table,
    'phone' || 'calls' => LucideIcons.phone,
    'video' => LucideIcons.video,
    'terminal' || 'console' => LucideIcons.terminal,
    'plus' || 'add' => LucideIcons.plus,
    'search' => LucideIcons.search,
    'check' || 'done' => LucideIcons.check,
    'x' || 'close' => LucideIcons.x,
    'send' => LucideIcons.sendHorizontal,
    'square' || 'stop' => LucideIcons.square,
    'copy' => LucideIcons.copy,
    'refresh' || 'refresh-cw' => LucideIcons.refreshCw,
    'sun' => LucideIcons.sun,
    'moon' => LucideIcons.moon,
    'user' || 'profile' => LucideIcons.user,
    'folder' || 'files' => LucideIcons.folder,
    'file-text' || 'notes' => LucideIcons.fileText,
    'check-square' || 'tasks' => LucideIcons.squareCheck,
    'chevron-right' => LucideIcons.chevronRight,
    'chevron-down' => LucideIcons.chevronDown,
    'shield' || 'vault' => LucideIcons.shield,
    'alert' || 'alert-triangle' || 'warning' => LucideIcons.triangleAlert,
    'activity' || 'pulse' => LucideIcons.activity,
    'wrench' || 'tool' => LucideIcons.wrench,
    'brain' => LucideIcons.brain,
    'trash' || 'archive' => LucideIcons.archive,
    'pin' => LucideIcons.pin,
    'external-link' => LucideIcons.externalLink,
    _ => LucideIcons.circleDot,
  };

  @override
  Widget build(BuildContext context) {
    final c = color ?? IcTheme.of(context).colors.inkMuted;
    return Icon(resolve(name), size: size, color: c);
  }
}
