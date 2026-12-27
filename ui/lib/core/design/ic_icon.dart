import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import 'ic_theme.dart';

final class IcIcon extends StatelessWidget {
  const IcIcon({super.key, required this.name, this.size = 16, this.color});

  final String name;
  final double size;
  final Color? color;

  static IconData resolve(String raw) => switch (raw.trim().toLowerCase()) {
    'sliders' || 'sliders-horizontal' => LucideIcons.slidersHorizontal,
    'settings' => LucideIcons.settings,
    'sparkles' || 'ai' || 'companion' => LucideIcons.sparkles,
    'plug' || 'link' || 'connections' => LucideIcons.plug,
    'link-2' => LucideIcons.link2,
    'palette' || 'appearance' => LucideIcons.palette,
    'messages-square' || 'chat' || 'ino' => LucideIcons.messagesSquare,
    'store' || 'marketplace' || 'package' => LucideIcons.store,
    'table' || 'gridcraft' || 'spreadsheet' => LucideIcons.table,
    'file-spreadsheet' => LucideIcons.fileSpreadsheet,
    'phone' || 'calls' => LucideIcons.phone,
    'phone-off' => LucideIcons.phoneOff,
    'video' => LucideIcons.video,
    'video-off' => LucideIcons.videoOff,
    'mic' || 'voice' => LucideIcons.mic,
    'mic-off' => LucideIcons.micOff,
    'volume-2' => LucideIcons.volume2,
    'terminal' || 'console' || 'command-center' => LucideIcons.terminal,
    'plus' || 'add' => LucideIcons.plus,
    'search' => LucideIcons.search,
    'check' || 'done' => LucideIcons.check,
    'circle-check-big' => LucideIcons.circleCheckBig,
    'x' || 'close' => LucideIcons.x,
    'send' => LucideIcons.sendHorizontal,
    'square' || 'stop' => LucideIcons.square,
    'copy' => LucideIcons.copy,
    'refresh' || 'refresh-cw' => LucideIcons.refreshCw,
    'rotate-cw' => LucideIcons.rotateCw,
    'sun' => LucideIcons.sun,
    'moon' => LucideIcons.moon,
    'user' || 'profile' => LucideIcons.user,
    'user-round' => LucideIcons.userRound,
    'user-plus' || 'people' => LucideIcons.userPlus,
    'folder' || 'files' => LucideIcons.folder,
    'folder-open' => LucideIcons.folderOpen,
    'file-text' || 'notes' => LucideIcons.fileText,
    'notebook-pen' => LucideIcons.notebookPen,
    'check-square' || 'tasks' => LucideIcons.squareCheck,
    'chevron-left' => LucideIcons.chevronLeft,
    'chevron-right' => LucideIcons.chevronRight,
    'chevron-down' => LucideIcons.chevronDown,
    'shield' || 'vault' => LucideIcons.shield,
    'shield-check' => LucideIcons.shieldCheck,
    'lock' => LucideIcons.lock,
    'key-round' => LucideIcons.keyRound,
    'alert' ||
    'alert-triangle' ||
    'triangle-alert' ||
    'warning' ||
    'danger' => LucideIcons.triangleAlert,
    'activity' || 'pulse' => LucideIcons.activity,
    'wrench' || 'tool' => LucideIcons.wrench,
    'brain' || 'memory' => LucideIcons.brain,
    'trash' || 'archive' => LucideIcons.archive,
    'trash-2' => LucideIcons.trash2,
    'pin' => LucideIcons.pin,
    'external-link' => LucideIcons.externalLink,
    'arrow-up' => LucideIcons.arrowUp,
    'at-sign' => LucideIcons.atSign,
    'bell' || 'notifications' => LucideIcons.bell,
    'calculator' => LucideIcons.calculator,
    'calendar' => LucideIcons.calendar,
    'clock' => LucideIcons.clock,
    'cloud' => LucideIcons.cloud,
    'code-xml' || 'devtools' => LucideIcons.codeXml,
    'columns-2' => LucideIcons.columns2,
    'compass' || 'browser' => LucideIcons.compass,
    'cpu' => LucideIcons.cpu,
    'database' || 'data-studio' => LucideIcons.database,
    'disc' => LucideIcons.disc,
    'eye' => LucideIcons.eye,
    'eye-off' => LucideIcons.eyeOff,
    'filter' => LucideIcons.filter,
    'globe' => LucideIcons.globe,
    'hand' => LucideIcons.hand,
    'hard-drive' => LucideIcons.hardDrive,
    'hash' || 'spaces' => LucideIcons.hash,
    'image' => LucideIcons.image,
    'images' || 'gallery' => LucideIcons.images,
    'keyboard' => LucideIcons.keyboard,
    'layout-grid' || 'apps' => LucideIcons.layoutGrid,
    'layers' || 'artcraft' || 'figcraft' => LucideIcons.layers,
    'list' => LucideIcons.list,
    'loader-circle' => LucideIcons.loaderCircle,
    'monitor-smartphone' ||
    'mesh' ||
    'desktop' => LucideIcons.monitorSmartphone,
    'monitor-up' => LucideIcons.monitorUp,
    'more-horizontal' => LucideIcons.ellipsis,
    'paperclip' => LucideIcons.paperclip,
    'pause' => LucideIcons.pause,
    'pen-tool' || 'markdraw' => LucideIcons.penTool,
    'play' => LucideIcons.play,
    'qr-code' => LucideIcons.qrCode,
    'tag' => LucideIcons.tag,
    _ => LucideIcons.circleDot,
  };

  @override
  Widget build(BuildContext context) {
    final c = color ?? IcTheme.of(context).colors.inkMuted;
    return Icon(resolve(name), size: size, color: c);
  }
}
