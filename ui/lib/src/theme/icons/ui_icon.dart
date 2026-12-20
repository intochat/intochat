import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

part 'ui_icon_catalog.dart';

const double uiIconSize = 18;

const List<String> uiIconCategories = <String>[
  'OS',
  'Code/DDD',
  'AI/Neurons',
  'Files',
  'Media',
  'Navigation',
  'Status',
  'Devices',
];

final class UiIconEntry {
  const UiIconEntry(this.slug, this.category, this.icon);

  final String slug;
  final String category;
  final IconData icon;
}

final Map<String, IconData> _catalogLookup = <String, IconData>{
  for (final entry in uiIconCatalog) entry.slug: entry.icon,
};

String _normalizeIconName(String raw) {
  final trimmed = raw.trim();
  if (trimmed.isEmpty) return '';
  final kebab = trimmed
      .replaceAllMapped(
        RegExp(r'([a-z0-9])([A-Z])'),
        (m) => '${m.group(1)}-${m.group(2)}',
      )
      .replaceAll(RegExp(r'[_\s]+'), '-')
      .toLowerCase();
  return kebab;
}

IconData? uiIcon(String name) {
  final normalized = _normalizeIconName(name);
  final direct = _catalogLookup[normalized];
  if (direct != null) return direct;

  return switch (normalized) {
    'check-circle' => LucideIcons.circleCheck,
    'alert' || 'alert-circle' => LucideIcons.circleAlert,
    'alert-triangle' || 'warning' => LucideIcons.triangleAlert,
    'x-circle' => LucideIcons.circleX,
    'help-circle' => LucideIcons.circleHelp,
    'chevron' => LucideIcons.chevronRight,
    'cog' => LucideIcons.settings,
    'sidebar' => LucideIcons.panelLeft,
    'add' => LucideIcons.plus,
    'more-horizontal' || 'more' => LucideIcons.ellipsis,
    'more-vertical' => LucideIcons.ellipsisVertical,
    'rotate' || 'refresh' => LucideIcons.rotateCcw,
    'spreadsheet' || 'sheet' => LucideIcons.sheet,
    'external' => LucideIcons.externalLink,
    'grid' || 'layout' => LucideIcons.layoutGrid,
    'fork' => LucideIcons.gitFork,
    'branch' => LucideIcons.gitBranch,
    'git-commit-horizontal' => LucideIcons.gitCommitHorizontal,
    'filter' => LucideIcons.funnel,
    'columns' => LucideIcons.columns3,
    'grip' => LucideIcons.gripVertical,
    'trash' => LucideIcons.trash2,
    'close' || 'clear' => LucideIcons.x,
    'ino' || 'widgets' || 'shapes' => LucideIcons.sparkles,
    'wand' => LucideIcons.wandSparkles,
    'edit' => LucideIcons.pencil,
    'chat' => LucideIcons.messageSquare,
    'film' => LucideIcons.clapperboard,
    'key' => LucideIcons.keyRound,
    'unlock' => LucideIcons.lockOpen,
    'sliders' => LucideIcons.slidersHorizontal,
    'bank' => LucideIcons.landmark,
    'chart' ||
    'bar-chart' ||
    'bar-chart-2' ||
    'bar-chart-3' ||
    'chart-bar' => LucideIcons.chartColumn,
    'line-chart' => LucideIcons.chartLine,
    'area-chart' => LucideIcons.chartArea,
    'pie-chart' => LucideIcons.chartPie,
    'home' => LucideIcons.house,
    'package' => LucideIcons.packagePlus,
    'window' => LucideIcons.appWindow,
    'check-square' => LucideIcons.listChecks,
    'user-plus' => LucideIcons.users,
    'share-2' => LucideIcons.externalLink,
    _ => null,
  };
}
