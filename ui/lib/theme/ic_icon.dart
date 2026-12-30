import 'package:flutter/widgets.dart';
import 'package:flutter_svg/flutter_svg.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// V8 UI Icon renderer: prefers bundled Phosphor UI SVGs (`assets/icons/phosphor/`)
/// for all 55 core OS glyphs (including `-fill` active variants) and falls back
/// cleanly to `LucideIcons` for extended slugs.
final class IcIcon extends StatelessWidget {
  const IcIcon({super.key, required this.name, this.size = 16, this.color});

  final String name;
  final double size;
  final Color? color;

  /// Canonical icon paired with each [IcStatusTone] (DESIGN.md §1 Principle 4/6:
  /// status color is always paired with an explicit icon, never a color-only dot).
  static String statusIconForTone(IcStatusTone tone) => switch (tone) {
    IcStatusTone.done => 'check',
    IcStatusTone.thinking => 'circle-notch',
    IcStatusTone.fault => 'warning',
    IcStatusTone.accent => 'hand',
    IcStatusTone.neutral => 'dots-three',
  };

  static const Set<String> _phosphorSlugs = {
    'arrow-square-out',
    'arrows-clockwise',
    'bell',
    'bell-fill',
    'caret-down',
    'caret-left',
    'caret-right',
    'chat-circle',
    'chat-circle-fill',
    'check',
    'circle-notch',
    'command',
    'copy',
    'desktop',
    'dots-three',
    'eye',
    'eye-slash',
    'folder',
    'folder-fill',
    'gear',
    'gear-fill',
    'hand',
    'hard-drives',
    'house',
    'house-fill',
    'key',
    'key-fill',
    'keyboard',
    'lock',
    'lock-fill',
    'magnifying-glass',
    'microphone',
    'minus',
    'moon',
    'moon-fill',
    'paper-plane-right',
    'plugs-connected',
    'plugs-connected-fill',
    'plus',
    'power',
    'shield-check',
    'shield-check-fill',
    'sliders-horizontal',
    'sparkle',
    'sparkle-fill',
    'squares-four',
    'squares-four-fill',
    'sun',
    'sun-fill',
    'trash',
    'users',
    'users-fill',
    'warning',
    'warning-fill',
    'x',
  };

  /// Maps canonical Phosphor names and legacy Lucide aliases to a Phosphor SVG asset path.
  static String? resolvePhosphorAsset(String raw) {
    final norm = raw.trim().toLowerCase();
    final mapped = switch (norm) {
      'chevron-down' => 'caret-down',
      'chevron-left' => 'caret-left',
      'chevron-right' => 'caret-right',
      'settings' => 'gear',
      'sparkles' || 'ai' || 'companion' => 'sparkle',
      'search' => 'magnifying-glass',
      'send' => 'paper-plane-right',
      'refresh' || 'refresh-cw' || 'rotate-cw' => 'arrows-clockwise',
      'layout-grid' || 'apps' => 'squares-four',
      'plug' || 'connections' => 'plugs-connected',
      'trash-2' => 'trash',
      'alert' ||
      'alert-circle' ||
      'alert-triangle' ||
      'triangle-alert' ||
      'danger' => 'warning',
      'eye-off' => 'eye-slash',
      'key-round' => 'key',
      'mic' || 'voice' => 'microphone',
      'more-horizontal' => 'dots-three',
      'external-link' => 'arrow-square-out',
      'loader-circle' => 'circle-notch',
      'messages-square' || 'chat' || 'ino' => 'chat-circle',
      'hard-drive' => 'hard-drives',
      'notifications' => 'bell',
      'files' => 'folder',
      'people' => 'users',
      'sliders' => 'sliders-horizontal',
      'close' => 'x',
      'add' => 'plus',
      'done' => 'check',
      'shield-fill' => 'shield-check-fill',
      _ => norm,
    };
    return _phosphorSlugs.contains(mapped)
        ? 'assets/icons/phosphor/$mapped.svg'
        : null;
  }

  static IconData resolve(String raw) => switch (raw.trim().toLowerCase()) {
    'sliders' || 'sliders-horizontal' => LucideIcons.slidersHorizontal,
    'settings' || 'gear' || 'gear-fill' => LucideIcons.settings,
    'sparkles' ||
    'sparkle' ||
    'sparkle-fill' ||
    'ai' ||
    'companion' => LucideIcons.sparkles,
    'plug' || 'plugs-connected' || 'link' || 'connections' => LucideIcons.plug,
    'link-2' => LucideIcons.link2,
    'palette' || 'appearance' => LucideIcons.palette,
    'messages-square' ||
    'chat-circle' ||
    'chat' ||
    'ino' => LucideIcons.messagesSquare,
    'store' || 'marketplace' || 'package' => LucideIcons.store,
    'table' || 'gridcraft' || 'spreadsheet' => LucideIcons.table,
    'file-spreadsheet' => LucideIcons.fileSpreadsheet,
    'phone' || 'calls' => LucideIcons.phone,
    'phone-off' => LucideIcons.phoneOff,
    'video' => LucideIcons.video,
    'video-off' => LucideIcons.videoOff,
    'mic' || 'microphone' || 'voice' => LucideIcons.mic,
    'mic-off' => LucideIcons.micOff,
    'volume-2' => LucideIcons.volume2,
    'terminal' || 'console' || 'command-center' => LucideIcons.terminal,
    'plus' || 'add' => LucideIcons.plus,
    'minus' => LucideIcons.minus,
    'search' || 'magnifying-glass' => LucideIcons.search,
    'check' || 'done' => LucideIcons.check,
    'circle-check-big' => LucideIcons.circleCheckBig,
    'x' || 'close' => LucideIcons.x,
    'send' || 'paper-plane-right' => LucideIcons.sendHorizontal,
    'square' || 'stop' => LucideIcons.square,
    'copy' => LucideIcons.copy,
    'refresh' || 'refresh-cw' || 'arrows-clockwise' => LucideIcons.refreshCw,
    'rotate-cw' => LucideIcons.rotateCw,
    'sun' || 'sun-fill' => LucideIcons.sun,
    'moon' || 'moon-fill' => LucideIcons.moon,
    'user' || 'profile' => LucideIcons.user,
    'user-round' => LucideIcons.userRound,
    'user-plus' || 'users' || 'users-fill' || 'people' => LucideIcons.userPlus,
    'folder' || 'folder-fill' || 'files' => LucideIcons.folder,
    'folder-open' => LucideIcons.folderOpen,
    'file-text' || 'notes' => LucideIcons.fileText,
    'notebook-pen' => LucideIcons.notebookPen,
    'check-square' || 'tasks' => LucideIcons.squareCheck,
    'chevron-left' || 'caret-left' => LucideIcons.chevronLeft,
    'chevron-right' || 'caret-right' => LucideIcons.chevronRight,
    'chevron-down' || 'caret-down' => LucideIcons.chevronDown,
    'shield' || 'vault' => LucideIcons.shield,
    'shield-check' || 'shield-check-fill' => LucideIcons.shieldCheck,
    'lock' || 'lock-fill' => LucideIcons.lock,
    'key' || 'key-fill' || 'key-round' => LucideIcons.keyRound,
    'alert' ||
    'alert-triangle' ||
    'triangle-alert' ||
    'warning' ||
    'warning-fill' ||
    'danger' => LucideIcons.triangleAlert,
    'activity' || 'pulse' => LucideIcons.activity,
    'wrench' || 'tool' => LucideIcons.wrench,
    'brain' || 'memory' => LucideIcons.brain,
    'trash' || 'trash-2' => LucideIcons.trash2,
    'archive' => LucideIcons.archive,
    'pin' => LucideIcons.pin,
    'external-link' || 'arrow-square-out' => LucideIcons.externalLink,
    'arrow-up' => LucideIcons.arrowUp,
    'arrow-down' => LucideIcons.arrowDown,
    'arrow-left' => LucideIcons.arrowLeft,
    'arrow-right' => LucideIcons.arrowRight,
    'at-sign' => LucideIcons.atSign,
    'bell' || 'bell-fill' || 'notifications' => LucideIcons.bell,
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
    'eye-off' || 'eye-slash' => LucideIcons.eyeOff,
    'filter' => LucideIcons.filter,
    'globe' => LucideIcons.globe,
    'hand' => LucideIcons.hand,
    'hard-drive' || 'hard-drives' => LucideIcons.hardDrive,
    'hash' || 'spaces' => LucideIcons.hash,
    'house' || 'house-fill' => LucideIcons.house,
    'image' => LucideIcons.image,
    'images' || 'gallery' => LucideIcons.images,
    'keyboard' => LucideIcons.keyboard,
    'layout-grid' ||
    'squares-four' ||
    'squares-four-fill' ||
    'apps' => LucideIcons.layoutGrid,
    'layers' || 'artcraft' || 'figcraft' => LucideIcons.layers,
    'list' => LucideIcons.list,
    'loader-circle' || 'circle-notch' => LucideIcons.loaderCircle,
    'monitor-smartphone' ||
    'mesh' ||
    'desktop' => LucideIcons.monitorSmartphone,
    'monitor-up' => LucideIcons.monitorUp,
    'more-horizontal' || 'dots-three' => LucideIcons.ellipsis,
    'paperclip' => LucideIcons.paperclip,
    'pause' => LucideIcons.pause,
    'pencil' || 'edit' || 'edit-2' || 'edit-3' => LucideIcons.pencil,
    'pen-tool' || 'markdraw' => LucideIcons.penTool,
    'play' => LucideIcons.play,
    'power' => LucideIcons.power,
    'qr-code' => LucideIcons.qrCode,
    'tag' => LucideIcons.tag,
    'command' => LucideIcons.command,
    'help-circle' || 'help' => LucideIcons.circleHelp,
    'book-open' || 'docs' => LucideIcons.bookOpen,
    'bug' => LucideIcons.bug,
    _ => LucideIcons.circleDot,
  };

  @override
  Widget build(BuildContext context) {
    final c = color ?? IcTheme.of(context).colors.inkMuted;
    final phosphor = resolvePhosphorAsset(name);
    if (phosphor != null) {
      return SvgPicture.asset(
        phosphor,
        width: size,
        height: size,
        colorFilter: ColorFilter.mode(c, BlendMode.srcIn),
      );
    }
    return Icon(resolve(name), size: size, color: c);
  }
}
