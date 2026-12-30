import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

abstract final class UiV5NodeParser {
  static UiNode? tryParse(String kind, Map<String, dynamic> json) =>
      switch (kind) {
        'navigationView' => NavigationViewUiNode(
          key: _str(json['key']),
          items: [
            for (final it in _list(json['items']))
              if (it is Map)
                NavItemUiModel(
                  id: _str(it['id']),
                  label: _str(it['label']),
                  icon: _str(it['icon'], 'circle'),
                  selected: it['selected'] == true,
                  danger: it['danger'] == true,
                  dividerBefore: it['dividerBefore'] == true,
                  onSelect: UiCommand.fromJson(it['onSelect']),
                ),
          ],
          content: _node(json['content']) ?? const EmptyStateUiNode(title: ''),
          sidebarWidth: _num(json['sidebarWidth'], 248),
          searchKey: _strOrNull(json['searchKey']),
          searchValue: _strOrNull(json['searchValue']),
          searchPlaceholder: _strOrNull(json['searchPlaceholder']),
          onSearch: UiCommand.fromJson(json['onSearch']),
          onSelect: UiCommand.fromJson(json['onSelect']),
          contentFullViewport: json['contentFullViewport'] == true,
          compact: json['compact'] == true,
          showCaret: json['showCaret'] != false,
        ),
        'dockPanel' => DockPanelUiNode(
          key: _str(json['key']),
          center: _node(json['center']) ?? const EmptyStateUiNode(title: ''),
          top: _node(json['top']),
          bottom: _node(json['bottom']),
          left: _node(json['left']),
          right: _node(json['right']),
          gap: _num(json['gap'], 0),
        ),
        'modalOverlay' => ModalOverlayUiNode(
          key: _str(json['key']),
          title: _str(json['title']),
          content: _node(json['content']) ?? const EmptyStateUiNode(title: ''),
          width: _num(json['width'], 520),
          secureCaptureGuard: json['secureCaptureGuard'] == true,
          onClose: UiCommand.fromJson(json['onClose']),
        ),
        'drawer' => DrawerUiNode(
          key: _str(json['key']),
          title: _str(json['title']),
          content: _node(json['content']) ?? const EmptyStateUiNode(title: ''),
          width: _num(json['width'], 380),
          onClose: UiCommand.fromJson(json['onClose']),
          subtitle: _strOrNull(json['subtitle']),
        ),
        'popover' => PopoverUiNode(
          key: _str(json['key']),
          anchor: _node(json['anchor']) ?? const EmptyStateUiNode(title: ''),
          content: _node(json['content']) ?? const EmptyStateUiNode(title: ''),
          open: json['open'] == true,
          onDismiss: UiCommand.fromJson(json['onDismiss']),
          placement: _str(json['placement'], 'below'),
          title: _strOrNull(json['title']),
        ),
        'scrollViewer' => ScrollViewerUiNode(
          key: _str(json['key']),
          child: _node(json['child']) ?? const EmptyStateUiNode(title: ''),
          maxContentWidth: json['maxContentWidth'] is num
              ? (json['maxContentWidth'] as num).toDouble()
              : null,
          padding: _num(json['padding'], 0),
        ),
        'expander' => ExpanderUiNode(
          key: _str(json['key']),
          title: _str(json['title']),
          content: _node(json['content']) ?? const EmptyStateUiNode(title: ''),
          expanded: json['expanded'] == true,
          subtitle: _strOrNull(json['subtitle']),
          icon: _strOrNull(json['icon']),
          onToggle: UiCommand.fromJson(json['onToggle']),
          trailing: _node(json['trailing']),
        ),
        'commandBar' => CommandBarUiNode(
          key: _str(json['key']),
          primary: _nodes(json['primary']),
          secondary: _nodes(json['secondary']),
        ),
        'breadcrumbBar' => BreadcrumbBarUiNode(
          key: _str(json['key']),
          segments: [
            for (final s in _list(json['segments']))
              if (s is Map)
                BreadcrumbItemUiModel(
                  id: _str(s['id']),
                  label: _str(s['label']),
                  icon: _strOrNull(s['icon']),
                ),
          ],
          onSelect: UiCommand.fromJson(json['onSelect']),
        ),
        'statusBar' => StatusBarUiNode(
          key: _str(json['key']),
          leading: _nodes(json['leading']),
          trailing: _nodes(json['trailing']),
          framed: json['framed'] == true,
        ),
        'stepFlow' => StepFlowUiNode(
          key: _str(json['key']),
          currentStep: _int(json['currentStep'], 1),
          totalSteps: _int(json['totalSteps'], 1),
          content: _node(json['content']) ?? const EmptyStateUiNode(title: ''),
          brandLabel: _str(json['brandLabel'], 'IntoChat'),
          brandMonogram: _str(json['brandMonogram'], 'IC|'),
          stepLabel: _strOrNull(json['stepLabel']),
          footerNote: _strOrNull(json['footerNote']),
          maxContentWidth: _num(json['maxContentWidth'], 820),
          topAction: _node(json['topAction']),
          backAction: _node(json['backAction']),
          nextAction: _node(json['nextAction']),
        ),
        'mascotStage' => MascotStageUiNode(
          key: _str(json['key']),
          activeMascotId: _str(json['activeMascotId'], 'ino'),
          lottieAsset: _str(json['lottieAsset']),
          stateMarker: _strOrNull(json['stateMarker']),
          caption: _strOrNull(json['caption']),
          haloSize: _num(json['haloSize'], 156),
          totalItems: _int(json['totalItems'], 10),
          activeIndex: _int(json['activeIndex'], 0),
          prevLottieAsset: _strOrNull(json['prevLottieAsset']),
          nextLottieAsset: _strOrNull(json['nextLottieAsset']),
          onPrev: UiCommand.fromJson(json['onPrev']),
          onNext: UiCommand.fromJson(json['onNext']),
          orbitalNodes: _parseOrbitalNodes(json['orbitalNodes']),
          orbitalCommands: _parseOrbitalCommands(json['orbitalNodes']),
          dockedExternally: json['dockedExternally'] == true,
          dockedCaption: _strOrNull(json['dockedCaption']),
          adaptThemeColors: json['adaptThemeColors'] == true,
          colorPalette: json['colorPalette'] is Map
              ? {
                  for (final e in (json['colorPalette'] as Map).entries)
                    '${e.key}': '${e.value}',
                }
              : null,
        ),
        'brandIcon' => BrandIconUiNode(
          key: _str(json['key']),
          assetId: _str(json['assetId']),
          size: _num(json['size'], 24),
          isAppTile: json['isAppTile'] == true,
        ),
        'keyCap' => KeyCapUiNode(
          label: _str(json['label']),
          flat: json['flat'] == true,
          keys: json['keys'] is List
              ? [for (final k in json['keys'] as List) '$k']
              : null,
        ),
        'hyperlinkPill' => HyperlinkPillUiNode(
          key: _str(json['key']),
          label: _str(json['label']),
          appIcon: _strOrNull(json['appIcon']),
          brandAsset: _strOrNull(json['brandAsset']),
          inlineLink: json['inlineLink'] == true,
          intent: UiIntent.fromJson(json['intent']),
          command: UiCommand.fromJson(json['command']),
        ),
        'taskProgressCard' => TaskProgressCardUiNode(
          key: _str(json['key']),
          title: _str(json['title']),
          steps: [
            for (final st in _list(json['steps']))
              if (st is Map)
                TaskProgressStepUiModel(
                  label: _str(st['label']),
                  status: _str(st['status'], 'pending'),
                ),
          ],
          collapsible: json['collapsible'] != false,
        ),
        'chartCard' => ChartCardUiNode(
          key: _str(json['key']),
          title: _str(json['title']),
          chartKind: _str(json['chartKind'], 'bar'),
          series: [
            for (final s in _list(json['series']))
              if (s is Map)
                ChartSeriesUiModel(
                  label: _str(s['label']),
                  value: _num(s['value'], 0),
                  target: s['target'] is num
                      ? (s['target'] as num).toDouble()
                      : null,
                ),
          ],
          action: _node(json['action']),
        ),
        'markdrawCard' => MarkdrawCardUiNode(
          key: _str(json['key']),
          diagramId: _str(json['diagramId']),
          revision: _int(json['revision'], 0),
          svgMarkup: _str(json['svgMarkup']),
          openAction: _node(json['openAction']),
        ),
        'voiceClipCard' => VoiceClipCardUiNode(
          key: _str(json['key']),
          clipId: _str(json['clipId']),
          durationLabel: _str(json['durationLabel'], '0:00'),
          transcriptExcerpt: _strOrNull(json['transcriptExcerpt']),
          onPlay: UiCommand.fromJson(json['onPlay']),
          progress: _num(json['progress'], 0.45),
          waveform: json['waveform'] is List
              ? [
                  for (final v in json['waveform'] as List)
                    if (v is num) v.toDouble(),
                ]
              : null,
        ),
        'coloredTabStrip' => ColoredTabStripUiNode(
          key: _str(json['key']),
          tabs: [
            for (final tb in _list(json['tabs']))
              if (tb is Map)
                ColoredTabUiModel(
                  id: _str(tb['id']),
                  label: _str(tb['label']),
                  colorHex: _str(tb['colorHex'], '#1F5EFF'),
                  selected: tb['selected'] == true,
                  renameable: tb['renameable'] != false,
                ),
          ],
          onSelect:
              UiCommand.fromJson(json['onSelect']) ??
              const UiCommand(target: '.', signal: 'tab.select'),
          onRename: UiCommand.fromJson(json['onRename']),
          onClose: UiCommand.fromJson(json['onClose']),
          onAdd: UiCommand.fromJson(json['onAdd']),
        ),
        'mediaGrid' => MediaGridUiNode(
          key: _str(json['key']),
          items: [
            for (final m in _list(json['items']))
              if (m is Map)
                MediaGridItemUiModel(
                  id: _str(m['id']),
                  title: _str(m['title']),
                  thumbnailUri: _str(m['thumbnailUri']),
                  subtitle: _strOrNull(m['subtitle']),
                  onSelect: UiCommand.fromJson(m['onSelect']),
                ),
          ],
          columns: _int(json['columns'], 3),
        ),
        'callDock' => CallDockUiNode(
          key: _str(json['key']),
          actions: [
            for (final a in _list(json['actions']))
              if (a is Map)
                CallDockActionUiModel(
                  key: _str(a['key']),
                  icon: _str(a['icon'], 'circle'),
                  tooltip: _str(a['tooltip']),
                  label: _strOrNull(a['label']),
                  tone: _str(a['tone'], 'neutral'),
                  command: UiCommand.fromJson(a['command']),
                  intent: UiIntent.fromJson(a['intent']),
                ),
          ],
        ),
        'graphCanvas' => GraphCanvasUiNode(
          key: _str(json['key']),
          queryText: _str(json['queryText']),
          nodes: [
            for (final n in _list(json['nodes']))
              if (n is Map)
                GraphNodeItemUiModel(
                  id: _str(n['id']),
                  label: _str(n['label']),
                  tone: _str(n['tone'], 'neutral'),
                  x: _num(n['x'], 0),
                  y: _num(n['y'], 0),
                ),
          ],
          edges: [
            for (final e in _list(json['edges']))
              if (e is Map)
                GraphEdgeItemUiModel(
                  fromId: _str(e['fromId']),
                  toId: _str(e['toId']),
                  label: _str(e['label']),
                ),
          ],
        ),
        'filterChipBar' => FilterChipBarUiNode(
          key: _str(json['key']),
          chips: [
            for (final c in _list(json['chips']))
              if (c is Map)
                FilterChipItemUiModel(
                  id: _str(c['id']),
                  label: _str(c['label']),
                  selected: c['selected'] == true,
                  count: c['count'] is num ? (c['count'] as num).toInt() : null,
                  colorHex: _strOrNull(c['colorHex']),
                ),
          ],
          onToggle:
              UiCommand.fromJson(json['onToggle']) ??
              const UiCommand(target: '.', signal: 'filter.toggle'),
          onClearAll: UiCommand.fromJson(json['onClearAll']),
        ),
        'treeView' => TreeViewUiNode(
          key: _str(json['key']),
          items: _treeItems(json['items']),
          selectedId: _strOrNull(json['selectedId']),
          onSelect: UiCommand.fromJson(json['onSelect']),
          framed: json['framed'] != false,
        ),
        'propertyGrid' => PropertyGridUiNode(
          key: _str(json['key']),
          title: _strOrNull(json['title']),
          entries: [
            for (final e in _list(json['entries']))
              if (e is Map)
                PropertyGridRowUiModel(
                  label: _str(e['label']),
                  value: _str(e['value']),
                  copyable: e['copyable'] == true,
                  badge: _strOrNull(e['badge']),
                ),
          ],
        ),
        'metricCard' => MetricCardUiNode(
          key: _str(json['key']),
          label: _str(json['label']),
          value: _str(json['value']),
          delta: _strOrNull(json['delta']),
          deltaTone: _str(json['deltaTone'], 'neutral'),
          icon: _strOrNull(json['icon']),
        ),
        'fileEntryRow' => FileEntryRowUiNode(
          key: _str(json['key']),
          name: _str(json['name']),
          isFolder: json['isFolder'] == true,
          iconAsset: _strOrNull(json['iconAsset']),
          isAppTile: json['isAppTile'] == true,
          sourceBadge: _strOrNull(json['sourceBadge']),
          sizeLabel: _strOrNull(json['sizeLabel']),
          modifiedLabel: _strOrNull(json['modifiedLabel']),
          actionLabel: _strOrNull(json['actionLabel']),
          selected: json['selected'] == true,
          onSelect: UiCommand.fromJson(json['onSelect']),
          onAction: UiCommand.fromJson(json['onAction']),
          actionIntent: UiIntent.fromJson(json['actionIntent']),
          onMenu: UiCommand.fromJson(json['onMenu']),
        ),
        'fileGridCard' => FileGridCardUiNode(
          key: _str(json['key']),
          name: _str(json['name']),
          isFolder: json['isFolder'] == true,
          iconAsset: _strOrNull(json['iconAsset']),
          isAppTile: json['isAppTile'] == true,
          sourceBadge: _strOrNull(json['sourceBadge']),
          metaLabel: _strOrNull(json['metaLabel']),
          selected: json['selected'] == true,
          onSelect: UiCommand.fromJson(json['onSelect']),
          onMenu: UiCommand.fromJson(json['onMenu']),
        ),
        'commandPalette' => CommandPaletteUiNode(
          key: _str(json['key']),
          title: _str(json['title'], 'Command Center'),
          query: _str(json['query']),
          items: _nodes(json['items']),
          placeholder: _str(
            json['placeholder'],
            'Search apps, settings, or ask Assistant...',
          ),
          shortcutHint: _strOrNull(json['shortcutHint']),
          brandAsset: _strOrNull(json['brandAsset']),
          onQueryChanged: UiCommand.fromJson(json['onQueryChanged']),
          onExecute: UiCommand.fromJson(json['onExecute']),
          autoFocus: json['autoFocus'] != false,
          tabIndex: json['tabIndex'] is num
              ? (json['tabIndex'] as num).toInt()
              : null,
        ),
        _ => null,
      };
}

List<MascotOrbitalNodeModel> _parseOrbitalNodes(Object? raw) => [
  for (final item in _list(raw))
    if (item is Map)
      MascotOrbitalNodeModel(
        key: _str(item['key']),
        eyebrow: _str(item['eyebrow']),
        title: _str(item['title']),
        subtitle: _strOrNull(item['subtitle']),
        highlight: item['highlight'] == true,
        checked: item['checked'] != false,
      ),
];

Map<String, UiCommand> _parseOrbitalCommands(Object? raw) {
  final cmds = <String, UiCommand>{};
  for (final item in _list(raw)) {
    if (item is Map) {
      final k = _str(item['key']);
      final cmd = UiCommand.fromJson(item['onSelect']);
      if (cmd != null && k.isNotEmpty) cmds[k] = cmd;
    }
  }
  return cmds;
}

List<TreeItemUiModel> _treeItems(Object? raw) => [
  for (final item in _list(raw))
    if (item is Map)
      TreeItemUiModel(
        id: _str(item['id']),
        label: _str(item['label']),
        icon: _strOrNull(item['icon']),
        brandAsset: _strOrNull(item['brandAsset']),
        badge: _strOrNull(item['badge']),
        expanded: item['expanded'] != false,
        children: _treeItems(item['children']),
      ),
];

UiNode? _node(Object? v) =>
    v is Map ? UiNode.parse(Map<String, dynamic>.from(v)) : null;
List<Object?> _list(Object? v) => v is List ? v : const [];
List<UiNode> _nodes(Object? v) => [
  for (final item in _list(v))
    if (item is Map) UiNode.parse(Map<String, dynamic>.from(item)),
];
String _str(Object? v, [String fallback = '']) => v?.toString() ?? fallback;
String? _strOrNull(Object? v) => v?.toString();
double _num(Object? v, double fallback) => v is num ? v.toDouble() : fallback;
int _int(Object? v, int fallback) => v is num ? v.toInt() : fallback;
