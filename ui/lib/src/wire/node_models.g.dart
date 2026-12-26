// This is a generated file - do not edit.
//
// Generated from DigitalBrain.UI by DartNodeModelsFacts (IntoChat.OS.Architecture.Tests.Unit).

// ignore_for_file: prefer_const_constructors

Map<String, dynamic> _map(Object? value) =>
    value is Map ? Map<String, dynamic>.from(value) : const <String, dynamic>{};

List<Object?> _list(Object? value) => value is List ? value : const [];

String _string(Object? value, [String fallback = '']) =>
    value is String ? value : fallback;

String? _stringOrNull(Object? value) => value is String ? value : null;

double _double(Object? value, [double fallback = 0]) =>
    value is num ? value.toDouble() : fallback;

double? _doubleOrNull(Object? value) => value is num ? value.toDouble() : null;

int _int(Object? value, [int fallback = 0]) =>
    value is num ? value.toInt() : fallback;

int? _intOrNull(Object? value) => value is num ? value.toInt() : null;

bool _bool(Object? value, [bool fallback = false]) =>
    value is bool ? value : fallback;

bool? _boolOrNull(Object? value) => value is bool ? value : null;

T _enum<T extends Enum>(List<T> values, Object? value) =>
    _enumOrNull(values, value) ?? values.first;

T? _enumOrNull<T extends Enum>(List<T> values, Object? value) {
  if (value is num) {
    final index = value.toInt();
    return index >= 0 && index < values.length ? values[index] : null;
  }
  final name = '$value'.toLowerCase();
  for (final candidate in values) {
    if (candidate.name.toLowerCase() == name) {
      return candidate;
    }
  }
  return null;
}

enum AppLaunch { windowed, maximized }

enum BadgeTone { neutral, accent, done, working, error }

enum ButtonVariant {
  primary,
  secondary,
  soft,
  ghost,
  dangerPrimary,
  dangerSecondary,
  link,
}

enum CanvasShape { rect, diamond, ellipse, frame, text, note, freedraw }

enum ControlSize { sm, md, lg }

enum DiffDiagnosticSeverity { info, warning, error }

enum DiffFileChangeKind { modified, added, deleted, renamed }

enum DiffLineKind { context, added, removed }

enum DiffVerdict { pending, passed, failed }

enum FieldKind { text, search, number, password, secret, suggest, multiline }

enum FormFieldKind { text, multiline, secret, number }

enum ImageFit { contain, cover }

enum IntentKind { copy, openWindow, openSettings }

enum ListSelectionMode { single, none }

enum SenderKind { self, human, agent }

enum StepperStatus { pending, active, done, error, skipped }

/// A node of a view, discriminated by `kind`.
sealed class Node {
  const Node();

  /// The wire discriminator.
  String get kind;

  static Node fromJson(Map<String, dynamic> json) => switch (json['kind']) {
    'column' => ColumnNode.fromJson(json),
    'row' => RowNode.fromJson(json),
    'grid' => GridNode.fromJson(json),
    'splitPane' => SplitPaneNode.fromJson(json),
    'surface' => SurfaceNode.fromJson(json),
    'divider' => DividerNode.fromJson(json),
    'spacer' => SpacerNode.fromJson(json),
    'collection' => CollectionNode.fromJson(json),
    'heading' => HeadingNode.fromJson(json),
    'text' => TextNode.fromJson(json),
    'markdown' => MarkdownNode.fromJson(json),
    'image' => ImageNode.fromJson(json),
    'jsonTree' => JsonTreeNode.fromJson(json),
    'badge' => BadgeNode.fromJson(json),
    'tagPill' => TagPillNode.fromJson(json),
    'keyCap' => KeyCapNode.fromJson(json),
    'field' => FieldNode.fromJson(json),
    'intent' => IntentNode.fromJson(json),
    'progress' => ProgressNode.fromJson(json),
    'infoBar' => InfoBarNode.fromJson(json),
    'toast' => ToastNode.fromJson(json),
    'card' => CardNode.fromJson(json),
    'button' => ButtonNode.fromJson(json),
    'iconButton' => IconButtonNode.fromJson(json),
    'dataTable' => DataTableNode.fromJson(json),
    'chart' => ChartNode.fromJson(json),
    'approvalCard' => ApprovalCardNode.fromJson(json),
    'choiceCard' => ChoiceCardNode.fromJson(json),
    'draftCard' => DraftCardNode.fromJson(json),
    'recordCard' => RecordCardNode.fromJson(json),
    'secretCard' => SecretCardNode.fromJson(json),
    'jobCard' => JobCardNode.fromJson(json),
    'brainScene' => BrainSceneNode.fromJson(json),
    'neuronRef' => NeuronRefNode.fromJson(json),
    'appShell' => AppShellNode.fromJson(json),
    'navItem' => NavItemNode.fromJson(json),
    'statCard' => StatCardNode.fromJson(json),
    'webBrowser' => WebBrowserNode.fromJson(json),
    'conversation' => ConversationNode.fromJson(json),
    'errorLine' => ErrorLineNode.fromJson(json),
    'emptyState' => EmptyStateNode.fromJson(json),
    'metricTile' => MetricTileNode.fromJson(json),
    'appTile' => AppTileNode.fromJson(json),
    'diffCard' => DiffCardNode.fromJson(json),
    'buttonControlView' => ButtonViewNode.fromJson(json),
    'checkBoxView' => CheckBoxViewNode.fromJson(json),
    'toggleSwitchView' => ToggleSwitchViewNode.fromJson(json),
    'expanderView' => ExpanderViewNode.fromJson(json),
    'tabStripView' => TabStripViewNode.fromJson(json),
    'comboBoxView' => ComboBoxViewNode.fromJson(json),
    'formView' => FormViewNode.fromJson(json),
    'liveChartView' => LiveChartViewNode.fromJson(json),
    'chatThreadView' => ChatThreadViewNode.fromJson(json),
    'queryTableView' => QueryTableViewNode.fromJson(json),
    'listBoxView' => ListBoxViewNode.fromJson(json),
    'kanbanView' => KanbanViewNode.fromJson(json),
    'stepperView' => StepperViewNode.fromJson(json),
    'treeView' => TreeViewNode.fromJson(json),
    'sliderView' => SliderViewNode.fromJson(json),
    'canvasView' => CanvasViewNode.fromJson(json),
    'codeDiffView' => CodeDiffViewNode.fromJson(json),
    'searchBoxView' => SearchBoxViewNode.fromJson(json),
    'settingsPage' => SettingsPageNode.fromJson(json),
    'settingsSection' => SettingsSectionNode.fromJson(json),
    'settingRow' => SettingRowNode.fromJson(json),
    'threadRow' => ThreadRowNode.fromJson(json),
    'masterDetail' => MasterDetailNode.fromJson(json),
    'workbenchPage' => WorkbenchPageNode.fromJson(json),
    'lottie' => LottieNode.fromJson(json),
    'codeBlock' => CodeBlockNode.fromJson(json),
    'actionRow' => ActionRowNode.fromJson(json),
    'errorBoundary' => ErrorBoundaryNode.fromJson(json),
    'masteryBadge' => MasteryBadgeNode.fromJson(json),
    'toggle' => ToggleNode.fromJson(json),
    'checkBox' => CheckBoxNode.fromJson(json),
    'slider' => SliderNode.fromJson(json),
    'select' => SelectNode.fromJson(json),
    'tabs' => TabsNode.fromJson(json),
    'kanbanBoard' => KanbanBoardNode.fromJson(json),
    'codeDiff' => CodeDiffNode.fromJson(json),
    'diagramCanvas' => DiagramCanvasNode.fromJson(json),
    'pagedTable' => PagedTableNode.fromJson(json),
    final kind => UnknownNode(kind is String ? kind : '', json),
  };
}

/// A kind this client does not know; the renderer shows it as unsupported.
final class UnknownNode extends Node {
  const UnknownNode(this.kind, this.json);
  @override
  final String kind;
  final Map<String, dynamic> json;
}

final class ActionRowNode extends Node {
  const ActionRowNode({
    required this.actions,
    required this.maxVisible,
    required this.overflowLabel,
    required this.gap,
    required this.alignment,
    required this.automationName,
  });

  @override
  String get kind => 'actionRow';

  final List<Node> actions;
  final int maxVisible;
  final String overflowLabel;
  final String gap;
  final String alignment;
  final String automationName;

  factory ActionRowNode.fromJson(Map<String, dynamic> json) => ActionRowNode(
    actions: [
      for (final item in _list(json['actions'])) Node.fromJson(_map(item)),
    ],
    maxVisible: _int(json['maxVisible'], 3),
    overflowLabel: _string(json['overflowLabel'], 'More'),
    gap: _string(json['gap'], 'sm'),
    alignment: _string(json['alignment'], 'start'),
    automationName: _string(json['automationName']),
  );
}

final class ActivityNode {
  const ActivityNode({
    required this.id,
    required this.title,
    required this.status,
    required this.detail,
    required this.icon,
    required this.category,
  });

  final String id;
  final String title;
  final String status;
  final String? detail;
  final String? icon;
  final String? category;

  factory ActivityNode.fromJson(Map<String, dynamic> json) => ActivityNode(
    id: _string(json['id']),
    title: _string(json['title']),
    status: _string(json['status'], 'done'),
    detail: _stringOrNull(json['detail']),
    icon: _stringOrNull(json['icon']),
    category: _stringOrNull(json['category']),
  );
}

final class AppShellNode extends Node {
  const AppShellNode({
    required this.key,
    required this.sidebar,
    required this.body,
    required this.toolbar,
    required this.inspector,
    required this.transition,
    required this.edgeToEdge,
    required this.windowStatus,
    required this.windowStatusLabel,
    required this.externalUrl,
    required this.sidebarResizable,
    required this.paneToggles,
    required this.automationName,
  });

  @override
  String get kind => 'appShell';

  final String key;
  final Node? sidebar;
  final Node body;
  final Node? toolbar;
  final Node? inspector;
  final String transition;
  final bool edgeToEdge;
  final String windowStatus;
  final String windowStatusLabel;
  final String externalUrl;
  final bool sidebarResizable;
  final bool paneToggles;
  final String automationName;

  factory AppShellNode.fromJson(Map<String, dynamic> json) => AppShellNode(
    key: _string(json['key']),
    sidebar: json['sidebar'] is Map
        ? Node.fromJson(_map(json['sidebar']))
        : null,
    body: Node.fromJson(_map(json['body'])),
    toolbar: json['toolbar'] is Map
        ? Node.fromJson(_map(json['toolbar']))
        : null,
    inspector: json['inspector'] is Map
        ? Node.fromJson(_map(json['inspector']))
        : null,
    transition: _string(json['transition']),
    edgeToEdge: _bool(json['edgeToEdge']),
    windowStatus: _string(json['windowStatus']),
    windowStatusLabel: _string(json['windowStatusLabel']),
    externalUrl: _string(json['externalUrl']),
    sidebarResizable: _bool(json['sidebarResizable'], true),
    paneToggles: _bool(json['paneToggles'], true),
    automationName: _string(json['automationName']),
  );
}

final class AppTileNode extends Node {
  const AppTileNode({
    required this.key,
    required this.appId,
    required this.title,
    required this.icon,
    required this.category,
    required this.launch,
    required this.dock,
    required this.appKind,
    required this.description,
    required this.command,
    required this.automationName,
  });

  @override
  String get kind => 'appTile';

  final String key;
  final String appId;
  final String title;
  final String? icon;
  final String? category;
  final AppLaunch launch;
  final int? dock;
  final String appKind;
  final String? description;
  final Command? command;
  final String automationName;

  factory AppTileNode.fromJson(Map<String, dynamic> json) => AppTileNode(
    key: _string(json['key']),
    appId: _string(json['appId']),
    title: _string(json['title']),
    icon: _stringOrNull(json['icon']),
    category: _stringOrNull(json['category']),
    launch: _enum(AppLaunch.values, json['launch']),
    dock: _intOrNull(json['dock']),
    appKind: _string(json['appKind'], 'compiled'),
    description: _stringOrNull(json['description']),
    command: json['command'] is Map
        ? Command.fromJson(_map(json['command']))
        : null,
    automationName: _string(json['automationName']),
  );
}

final class AppView {
  const AppView({required this.title, required this.root});

  final String title;
  final Node root;

  factory AppView.fromJson(Map<String, dynamic> json) => AppView(
    title: _string(json['title']),
    root: Node.fromJson(_map(json['root'])),
  );
}

final class ApprovalCardNode extends Node {
  const ApprovalCardNode({
    required this.key,
    required this.id,
    required this.title,
    required this.summary,
    required this.rows,
    required this.valueLabel,
    required this.systemName,
    required this.status,
    required this.resolve,
    required this.sourceNeuronUri,
    required this.icon,
    required this.capabilityLabel,
    required this.automationName,
  });

  @override
  String get kind => 'approvalCard';

  final String key;
  final String id;
  final String title;
  final String summary;
  final List<ApprovalRowNode> rows;
  final String valueLabel;
  final String systemName;
  final String status;
  final Resolve? resolve;
  final String? sourceNeuronUri;
  final String? icon;
  final String? capabilityLabel;
  final String automationName;

  factory ApprovalCardNode.fromJson(Map<String, dynamic> json) =>
      ApprovalCardNode(
        key: _string(json['key']),
        id: _string(json['id']),
        title: _string(json['title']),
        summary: _string(json['summary']),
        rows: [
          for (final item in _list(json['rows']))
            ApprovalRowNode.fromJson(_map(item)),
        ],
        valueLabel: _string(json['valueLabel'], 'Value'),
        systemName: _string(json['systemName'], 'DigitalBrain'),
        status: _string(json['status'], 'pending'),
        resolve: json['resolve'] is Map
            ? Resolve.fromJson(_map(json['resolve']))
            : null,
        sourceNeuronUri: _stringOrNull(json['sourceNeuronUri']),
        icon: _stringOrNull(json['icon']),
        capabilityLabel: _stringOrNull(json['capabilityLabel']),
        automationName: _string(json['automationName']),
      );
}

final class ApprovalRowNode {
  const ApprovalRowNode({
    required this.label,
    required this.oldValue,
    required this.newValue,
    required this.amount,
    required this.warn,
  });

  final String label;
  final String oldValue;
  final String newValue;
  final String? amount;
  final bool warn;

  factory ApprovalRowNode.fromJson(Map<String, dynamic> json) =>
      ApprovalRowNode(
        label: _string(json['label']),
        oldValue: _string(json['oldValue']),
        newValue: _string(json['newValue']),
        amount: _stringOrNull(json['amount']),
        warn: _bool(json['warn']),
      );
}

final class AttachmentNode {
  const AttachmentNode({
    required this.id,
    required this.kind,
    required this.fileName,
    required this.mediaType,
    required this.sizeBytes,
    required this.url,
    required this.durationMs,
    required this.transcript,
  });

  final String id;
  final String kind;
  final String fileName;
  final String mediaType;
  final int sizeBytes;
  final String url;
  final int? durationMs;
  final String? transcript;

  factory AttachmentNode.fromJson(Map<String, dynamic> json) => AttachmentNode(
    id: _string(json['id']),
    kind: _string(json['kind']),
    fileName: _string(json['fileName']),
    mediaType: _string(json['mediaType']),
    sizeBytes: _int(json['sizeBytes']),
    url: _string(json['url']),
    durationMs: _intOrNull(json['durationMs']),
    transcript: _stringOrNull(json['transcript']),
  );
}

final class BadgeNode extends Node {
  const BadgeNode({
    required this.label,
    required this.tone,
    required this.icon,
    required this.word,
  });

  @override
  String get kind => 'badge';

  final String label;
  final String tone;
  final String? icon;
  final bool word;

  factory BadgeNode.fromJson(Map<String, dynamic> json) => BadgeNode(
    label: _string(json['label']),
    tone: _string(json['tone'], 'neutral'),
    icon: _stringOrNull(json['icon']),
    word: _bool(json['word']),
  );
}

final class BrainGraphNode {
  const BrainGraphNode({
    required this.id,
    required this.label,
    required this.uri,
    required this.kind,
    required this.x,
    required this.y,
    required this.z,
    required this.status,
    required this.subtitle,
    required this.select,
  });

  final String id;
  final String label;
  final String uri;
  final String kind;
  final double x;
  final double y;
  final double z;
  final String status;
  final String? subtitle;
  final ButtonNode? select;

  factory BrainGraphNode.fromJson(Map<String, dynamic> json) => BrainGraphNode(
    id: _string(json['id']),
    label: _string(json['label']),
    uri: _string(json['uri']),
    kind: _string(json['kind']),
    x: _double(json['x']),
    y: _double(json['y']),
    z: _double(json['z']),
    status: _string(json['status'], 'idle'),
    subtitle: _stringOrNull(json['subtitle']),
    select: json['select'] is Map
        ? ButtonNode.fromJson(_map(json['select']))
        : null,
  );
}

final class BrainGraphSynapse {
  const BrainGraphSynapse({
    required this.fromId,
    required this.toId,
    required this.signalLabel,
    required this.active,
  });

  final String fromId;
  final String toId;
  final String? signalLabel;
  final bool active;

  factory BrainGraphSynapse.fromJson(Map<String, dynamic> json) =>
      BrainGraphSynapse(
        fromId: _string(json['fromId']),
        toId: _string(json['toId']),
        signalLabel: _stringOrNull(json['signalLabel']),
        active: _bool(json['active']),
      );
}

final class BrainSceneNode extends Node {
  const BrainSceneNode({
    required this.nodes,
    required this.synapses,
    required this.selectedId,
    required this.pauseRotation,
    required this.zoomTargetId,
    required this.targetZoom,
    required this.select,
  });

  @override
  String get kind => 'brainScene';

  final List<BrainGraphNode> nodes;
  final List<BrainGraphSynapse> synapses;
  final String? selectedId;
  final bool pauseRotation;
  final String? zoomTargetId;
  final double targetZoom;
  final Command? select;

  factory BrainSceneNode.fromJson(Map<String, dynamic> json) => BrainSceneNode(
    nodes: [
      for (final item in _list(json['nodes']))
        BrainGraphNode.fromJson(_map(item)),
    ],
    synapses: [
      for (final item in _list(json['synapses']))
        BrainGraphSynapse.fromJson(_map(item)),
    ],
    selectedId: _stringOrNull(json['selectedId']),
    pauseRotation: _bool(json['pauseRotation']),
    zoomTargetId: _stringOrNull(json['zoomTargetId']),
    targetZoom: _double(json['targetZoom']),
    select: json['select'] is Map
        ? Command.fromJson(_map(json['select']))
        : null,
  );
}

final class ButtonNode extends Node {
  const ButtonNode({
    required this.key,
    required this.label,
    required this.command,
    required this.intent,
    required this.enabled,
    required this.tone,
    required this.tooltip,
    required this.visible,
    required this.automationName,
    required this.style,
    required this.icon,
    required this.small,
    required this.variant,
    required this.size,
    required this.loading,
    required this.leading,
    required this.trailing,
  });

  @override
  String get kind => 'button';

  final String key;
  final String label;
  final Command? command;
  final IntentNode? intent;
  final bool enabled;
  final String tone;
  final String? tooltip;
  final bool visible;
  final String automationName;
  final Object? style;
  final String? icon;
  final bool small;
  final ButtonVariant? variant;
  final ControlSize? size;
  final bool loading;
  final Node? leading;
  final Node? trailing;

  factory ButtonNode.fromJson(Map<String, dynamic> json) => ButtonNode(
    key: _string(json['key']),
    label: _string(json['label']),
    command: json['command'] is Map
        ? Command.fromJson(_map(json['command']))
        : null,
    intent: json['intent'] is Map
        ? IntentNode.fromJson(_map(json['intent']))
        : null,
    enabled: _bool(json['enabled'], true),
    tone: _string(json['tone'], 'neutral'),
    tooltip: _stringOrNull(json['tooltip']),
    visible: _bool(json['visible'], true),
    automationName: _string(json['automationName']),
    style: json['style'],
    icon: _stringOrNull(json['icon']),
    small: _bool(json['small']),
    variant: _enumOrNull(ButtonVariant.values, json['variant']),
    size: _enumOrNull(ControlSize.values, json['size']),
    loading: _bool(json['loading']),
    leading: json['leading'] is Map
        ? Node.fromJson(_map(json['leading']))
        : null,
    trailing: json['trailing'] is Map
        ? Node.fromJson(_map(json['trailing']))
        : null,
  );
}

final class ButtonProps {
  const ButtonProps({
    required this.isEnabled,
    required this.automationName,
    required this.label,
    required this.tone,
    required this.icon,
    required this.compact,
    required this.tooltip,
    required this.onClick,
    required this.variant,
    required this.size,
    required this.isLoading,
    required this.shortcut,
  });

  final bool isEnabled;
  final String? automationName;
  final String label;
  final String? tone;
  final String? icon;
  final bool compact;
  final String? tooltip;
  final Command? onClick;
  final ButtonVariant? variant;
  final ControlSize? size;
  final bool isLoading;
  final String? shortcut;

  factory ButtonProps.fromJson(Map<String, dynamic> json) => ButtonProps(
    isEnabled: _bool(json['isEnabled'], true),
    automationName: _stringOrNull(json['automationName']),
    label: _string(json['label']),
    tone: _stringOrNull(json['tone']),
    icon: _stringOrNull(json['icon']),
    compact: _bool(json['compact']),
    tooltip: _stringOrNull(json['tooltip']),
    onClick: json['onClick'] is Map
        ? Command.fromJson(_map(json['onClick']))
        : null,
    variant: _enumOrNull(ButtonVariant.values, json['variant']),
    size: _enumOrNull(ControlSize.values, json['size']),
    isLoading: _bool(json['isLoading']),
    shortcut: _stringOrNull(json['shortcut']),
  );
}

final class ButtonViewNode extends Node {
  const ButtonViewNode({required this.key, required this.clickCount});

  @override
  String get kind => 'buttonControlView';

  final String key;
  final int clickCount;

  factory ButtonViewNode.fromJson(Map<String, dynamic> json) => ButtonViewNode(
    key: _string(json['key']),
    clickCount: _int(json['clickCount']),
  );
}

final class CanvasEdge {
  const CanvasEdge({
    required this.id,
    required this.fromNodeId,
    required this.toNodeId,
    required this.label,
    required this.directed,
  });

  final String id;
  final String fromNodeId;
  final String toNodeId;
  final String? label;
  final bool directed;

  factory CanvasEdge.fromJson(Map<String, dynamic> json) => CanvasEdge(
    id: _string(json['id']),
    fromNodeId: _string(json['fromNodeId']),
    toNodeId: _string(json['toNodeId']),
    label: _stringOrNull(json['label']),
    directed: _bool(json['directed'], true),
  );
}

final class CanvasElement {
  const CanvasElement({
    required this.id,
    required this.shape,
    required this.label,
    required this.x,
    required this.y,
    required this.width,
    required this.height,
    required this.color,
  });

  final String id;
  final CanvasShape shape;
  final String label;
  final double x;
  final double y;
  final double width;
  final double height;
  final String? color;

  factory CanvasElement.fromJson(Map<String, dynamic> json) => CanvasElement(
    id: _string(json['id']),
    shape: _enum(CanvasShape.values, json['shape']),
    label: _string(json['label']),
    x: _double(json['x']),
    y: _double(json['y']),
    width: _double(json['width'], 160.0),
    height: _double(json['height'], 64.0),
    color: _stringOrNull(json['color']),
  );
}

final class CanvasProps {
  const CanvasProps({
    required this.isEnabled,
    required this.automationName,
    required this.title,
    required this.document,
    required this.showGrid,
    required this.selectedElementId,
  });

  final bool isEnabled;
  final String? automationName;
  final String title;
  final String document;
  final bool showGrid;
  final String? selectedElementId;

  factory CanvasProps.fromJson(Map<String, dynamic> json) => CanvasProps(
    isEnabled: _bool(json['isEnabled'], true),
    automationName: _stringOrNull(json['automationName']),
    title: _string(json['title'], 'Canvas'),
    document: _string(json['document'], '/work/architecture.markdraw'),
    showGrid: _bool(json['showGrid'], true),
    selectedElementId: _stringOrNull(json['selectedElementId']),
  );
}

final class CanvasViewNode extends Node {
  const CanvasViewNode({
    required this.key,
    required this.revision,
    required this.elements,
    required this.edges,
    required this.selectedElementId,
    required this.error,
  });

  @override
  String get kind => 'canvasView';

  final String key;
  final int revision;
  final List<CanvasElement> elements;
  final List<CanvasEdge> edges;
  final String? selectedElementId;
  final String? error;

  factory CanvasViewNode.fromJson(Map<String, dynamic> json) => CanvasViewNode(
    key: _string(json['key']),
    revision: _int(json['revision']),
    elements: [
      for (final item in _list(json['elements']))
        CanvasElement.fromJson(_map(item)),
    ],
    edges: [
      for (final item in _list(json['edges'])) CanvasEdge.fromJson(_map(item)),
    ],
    selectedElementId: _stringOrNull(json['selectedElementId']),
    error: _stringOrNull(json['error']),
  );
}

final class CardNode extends Node {
  const CardNode({
    required this.title,
    required this.body,
    required this.children,
    required this.header,
    required this.footer,
    required this.style,
  });

  @override
  String get kind => 'card';

  final String title;
  final String body;
  final List<Node> children;
  final Node? header;
  final Node? footer;
  final Object? style;

  factory CardNode.fromJson(Map<String, dynamic> json) => CardNode(
    title: _string(json['title']),
    body: _string(json['body']),
    children: [
      for (final item in _list(json['children'])) Node.fromJson(_map(item)),
    ],
    header: json['header'] is Map ? Node.fromJson(_map(json['header'])) : null,
    footer: json['footer'] is Map ? Node.fromJson(_map(json['footer'])) : null,
    style: json['style'],
  );
}

final class ChartNode extends Node {
  const ChartNode({
    required this.chartKind,
    required this.title,
    required this.points,
    required this.comparePoints,
    required this.seriesName,
    required this.compareName,
    required this.sourceNeuronUri,
    required this.from,
    required this.prefix,
    required this.select,
  });

  @override
  String get kind => 'chart';

  final String chartKind;
  final String title;
  final List<ChartPointNode> points;
  final List<double>? comparePoints;
  final String seriesName;
  final String compareName;
  final String? sourceNeuronUri;
  final String from;
  final String prefix;
  final Command? select;

  factory ChartNode.fromJson(Map<String, dynamic> json) => ChartNode(
    chartKind: _string(json['chartKind']),
    title: _string(json['title']),
    points: [
      for (final item in _list(json['points']))
        ChartPointNode.fromJson(_map(item)),
    ],
    comparePoints: json['comparePoints'] == null
        ? null
        : [for (final item in _list(json['comparePoints'])) _double(item)],
    seriesName: _string(json['seriesName']),
    compareName: _string(json['compareName']),
    sourceNeuronUri: _stringOrNull(json['sourceNeuronUri']),
    from: _string(json['from'], 'DigitalBrain'),
    prefix: _string(json['prefix']),
    select: json['select'] is Map
        ? Command.fromJson(_map(json['select']))
        : null,
  );
}

final class ChartPointNode {
  const ChartPointNode({required this.label, required this.value});

  final String label;
  final double value;

  factory ChartPointNode.fromJson(Map<String, dynamic> json) => ChartPointNode(
    label: _string(json['label']),
    value: _double(json['value']),
  );
}

final class ChatThreadError {
  const ChatThreadError({
    required this.what,
    required this.detail,
    required this.actionLabel,
    required this.open,
    required this.retry,
  });

  final String what;
  final String? detail;
  final String? actionLabel;
  final String? open;
  final bool retry;

  factory ChatThreadError.fromJson(Map<String, dynamic> json) =>
      ChatThreadError(
        what: _string(json['what']),
        detail: _stringOrNull(json['detail']),
        actionLabel: _stringOrNull(json['actionLabel']),
        open: _stringOrNull(json['open']),
        retry: _bool(json['retry']),
      );
}

final class ChatThreadProps {
  const ChatThreadProps({
    required this.isEnabled,
    required this.automationName,
    required this.placeholder,
    required this.canSend,
    required this.activeModelLabel,
    required this.activeProviderIcon,
    required this.dictation,
    required this.status,
    required this.working,
    required this.emptyText,
    required this.error,
    required this.models,
    required this.activeModelId,
    required this.conversation,
    required this.readAloud,
    required this.talkConversation,
    required this.activeContextLabel,
    required this.waiting,
    required this.title,
    required this.presence,
    required this.avatarKind,
  });

  final bool isEnabled;
  final String? automationName;
  final String placeholder;
  final bool canSend;
  final String? activeModelLabel;
  final String? activeProviderIcon;
  final bool dictation;
  final String status;
  final bool working;
  final String? emptyText;
  final ChatThreadError? error;
  final List<ModelChoice>? models;
  final String? activeModelId;
  final String? conversation;
  final bool readAloud;
  final String? talkConversation;
  final String? activeContextLabel;
  final Node? waiting;
  final String? title;
  final String? presence;
  final String? avatarKind;

  factory ChatThreadProps.fromJson(Map<String, dynamic> json) =>
      ChatThreadProps(
        isEnabled: _bool(json['isEnabled'], true),
        automationName: _stringOrNull(json['automationName']),
        placeholder: _string(json['placeholder'], 'Message'),
        canSend: _bool(json['canSend'], true),
        activeModelLabel: _stringOrNull(json['activeModelLabel']),
        activeProviderIcon: _stringOrNull(json['activeProviderIcon']),
        dictation: _bool(json['dictation']),
        status: _string(json['status'], 'ready'),
        working: _bool(json['working']),
        emptyText: _stringOrNull(json['emptyText']),
        error: json['error'] is Map
            ? ChatThreadError.fromJson(_map(json['error']))
            : null,
        models: json['models'] == null
            ? null
            : [
                for (final item in _list(json['models']))
                  ModelChoice.fromJson(_map(item)),
              ],
        activeModelId: _stringOrNull(json['activeModelId']),
        conversation: _stringOrNull(json['conversation']),
        readAloud: _bool(json['readAloud']),
        talkConversation: _stringOrNull(json['talkConversation']),
        activeContextLabel: _stringOrNull(json['activeContextLabel']),
        waiting: json['waiting'] is Map
            ? Node.fromJson(_map(json['waiting']))
            : null,
        title: _stringOrNull(json['title']),
        presence: _stringOrNull(json['presence']),
        avatarKind: _stringOrNull(json['avatarKind']),
      );
}

final class ChatThreadViewNode extends Node {
  const ChatThreadViewNode({
    required this.key,
    required this.messages,
    required this.composer,
    required this.stop,
    required this.retry,
    required this.props,
    required this.selectModel,
    required this.pinModel,
  });

  @override
  String get kind => 'chatThreadView';

  final String key;
  final List<MessageNode> messages;
  final ComposerNode composer;
  final ButtonNode? stop;
  final ButtonNode? retry;
  final ChatThreadProps? props;
  final ModelSelectNode? selectModel;
  final ModelSelectNode? pinModel;

  factory ChatThreadViewNode.fromJson(Map<String, dynamic> json) =>
      ChatThreadViewNode(
        key: _string(json['key']),
        messages: [
          for (final item in _list(json['messages']))
            MessageNode.fromJson(_map(item)),
        ],
        composer: ComposerNode.fromJson(_map(json['composer'])),
        stop: json['stop'] is Map
            ? ButtonNode.fromJson(_map(json['stop']))
            : null,
        retry: json['retry'] is Map
            ? ButtonNode.fromJson(_map(json['retry']))
            : null,
        props: json['props'] is Map
            ? ChatThreadProps.fromJson(_map(json['props']))
            : null,
        selectModel: json['selectModel'] is Map
            ? ModelSelectNode.fromJson(_map(json['selectModel']))
            : null,
        pinModel: json['pinModel'] is Map
            ? ModelSelectNode.fromJson(_map(json['pinModel']))
            : null,
      );
}

final class CheckBoxProps {
  const CheckBoxProps({
    required this.isEnabled,
    required this.automationName,
    required this.label,
    required this.isOn,
    required this.onChange,
  });

  final bool isEnabled;
  final String? automationName;
  final String label;
  final bool? isOn;
  final Command? onChange;

  factory CheckBoxProps.fromJson(Map<String, dynamic> json) => CheckBoxProps(
    isEnabled: _bool(json['isEnabled'], true),
    automationName: _stringOrNull(json['automationName']),
    label: _string(json['label']),
    isOn: _boolOrNull(json['isOn']),
    onChange: json['onChange'] is Map
        ? Command.fromJson(_map(json['onChange']))
        : null,
  );
}

final class CheckBoxViewNode extends Node {
  const CheckBoxViewNode({required this.key, required this.isOn});

  @override
  String get kind => 'checkBoxView';

  final String key;
  final bool isOn;

  factory CheckBoxViewNode.fromJson(Map<String, dynamic> json) =>
      CheckBoxViewNode(key: _string(json['key']), isOn: _bool(json['isOn']));
}

final class ChoiceCardNode extends Node {
  const ChoiceCardNode({
    required this.id,
    required this.question,
    required this.options,
    required this.pickedIndex,
  });

  @override
  String get kind => 'choiceCard';

  final String id;
  final String question;
  final List<ChoiceOptionNode> options;
  final int? pickedIndex;

  factory ChoiceCardNode.fromJson(Map<String, dynamic> json) => ChoiceCardNode(
    id: _string(json['id']),
    question: _string(json['question']),
    options: [
      for (final item in _list(json['options']))
        ChoiceOptionNode.fromJson(_map(item)),
    ],
    pickedIndex: _intOrNull(json['pickedIndex']),
  );
}

final class ChoiceOptionNode {
  const ChoiceOptionNode({
    required this.title,
    required this.detail,
    required this.pick,
    required this.icon,
  });

  final String title;
  final String? detail;
  final ButtonNode? pick;
  final String? icon;

  factory ChoiceOptionNode.fromJson(Map<String, dynamic> json) =>
      ChoiceOptionNode(
        title: _string(json['title']),
        detail: _stringOrNull(json['detail']),
        pick: json['pick'] is Map
            ? ButtonNode.fromJson(_map(json['pick']))
            : null,
        icon: _stringOrNull(json['icon']),
      );
}

final class CodeDiffProps {
  const CodeDiffProps({
    required this.isEnabled,
    required this.automationName,
    required this.title,
    required this.splitMode,
  });

  final bool isEnabled;
  final String? automationName;
  final String title;
  final bool splitMode;

  factory CodeDiffProps.fromJson(Map<String, dynamic> json) => CodeDiffProps(
    isEnabled: _bool(json['isEnabled'], true),
    automationName: _stringOrNull(json['automationName']),
    title: _string(json['title'], 'Code Diff'),
    splitMode: _bool(json['splitMode']),
  );
}

final class CodeDiffViewNode extends Node {
  const CodeDiffViewNode({
    required this.key,
    required this.files,
    required this.reviewRound,
    required this.maxRounds,
    required this.verdict,
    required this.comments,
  });

  @override
  String get kind => 'codeDiffView';

  final String key;
  final List<DiffFileEntry> files;
  final int reviewRound;
  final int maxRounds;
  final DiffVerdict verdict;
  final List<DiffCommentEntry> comments;

  factory CodeDiffViewNode.fromJson(Map<String, dynamic> json) =>
      CodeDiffViewNode(
        key: _string(json['key']),
        files: [
          for (final item in _list(json['files']))
            DiffFileEntry.fromJson(_map(item)),
        ],
        reviewRound: _int(json['reviewRound']),
        maxRounds: _int(json['maxRounds']),
        verdict: _enum(DiffVerdict.values, json['verdict']),
        comments: [
          for (final item in _list(json['comments']))
            DiffCommentEntry.fromJson(_map(item)),
        ],
      );
}

final class CodeBlockNode extends Node {
  const CodeBlockNode({
    required this.code,
    required this.language,
    required this.title,
    required this.showLineNumbers,
    required this.allowCopy,
    required this.maxHeight,
    required this.automationName,
  });

  @override
  String get kind => 'codeBlock';

  final String code;
  final String language;
  final String? title;
  final bool showLineNumbers;
  final bool allowCopy;
  final double maxHeight;
  final String automationName;

  factory CodeBlockNode.fromJson(Map<String, dynamic> json) => CodeBlockNode(
    code: _string(json['code']),
    language: _string(json['language'], 'text'),
    title: _stringOrNull(json['title']),
    showLineNumbers: _bool(json['showLineNumbers'], true),
    allowCopy: _bool(json['allowCopy'], true),
    maxHeight: _double(json['maxHeight'], 360.0),
    automationName: _string(json['automationName']),
  );
}

final class CollectionNode extends Node {
  const CollectionNode({required this.entries});

  @override
  String get kind => 'collection';

  final List<Entry> entries;

  factory CollectionNode.fromJson(Map<String, dynamic> json) => CollectionNode(
    entries: [
      for (final item in _list(json['entries'])) Entry.fromJson(_map(item)),
    ],
  );
}

final class ColumnNode extends Node {
  const ColumnNode({
    required this.children,
    required this.gap,
    required this.padding,
    required this.extents,
  });

  @override
  String get kind => 'column';

  final List<Node> children;
  final double gap;
  final double padding;
  final List<double>? extents;

  factory ColumnNode.fromJson(Map<String, dynamic> json) => ColumnNode(
    children: [
      for (final item in _list(json['children'])) Node.fromJson(_map(item)),
    ],
    gap: _double(json['gap']),
    padding: _double(json['padding']),
    extents: json['extents'] == null
        ? null
        : [for (final item in _list(json['extents'])) _double(item)],
  );
}

final class ComboBoxOption {
  const ComboBoxOption({
    required this.id,
    required this.label,
    required this.icon,
    required this.subtitle,
  });

  final String id;
  final String label;
  final String? icon;
  final String? subtitle;

  factory ComboBoxOption.fromJson(Map<String, dynamic> json) => ComboBoxOption(
    id: _string(json['id']),
    label: _string(json['label']),
    icon: _stringOrNull(json['icon']),
    subtitle: _stringOrNull(json['subtitle']),
  );
}

final class ComboBoxProps {
  const ComboBoxProps({
    required this.isEnabled,
    required this.automationName,
    required this.header,
    required this.options,
    required this.selectedId,
    required this.onSelect,
  });

  final bool isEnabled;
  final String? automationName;
  final String header;
  final List<ComboBoxOption> options;
  final String? selectedId;
  final Command? onSelect;

  factory ComboBoxProps.fromJson(Map<String, dynamic> json) => ComboBoxProps(
    isEnabled: _bool(json['isEnabled'], true),
    automationName: _stringOrNull(json['automationName']),
    header: _string(json['header']),
    options: [
      for (final item in _list(json['options']))
        ComboBoxOption.fromJson(_map(item)),
    ],
    selectedId: _stringOrNull(json['selectedId']),
    onSelect: json['onSelect'] is Map
        ? Command.fromJson(_map(json['onSelect']))
        : null,
  );
}

final class ComboBoxViewNode extends Node {
  const ComboBoxViewNode({required this.key, required this.selectedId});

  @override
  String get kind => 'comboBoxView';

  final String key;
  final String? selectedId;

  factory ComboBoxViewNode.fromJson(Map<String, dynamic> json) =>
      ComboBoxViewNode(
        key: _string(json['key']),
        selectedId: _stringOrNull(json['selectedId']),
      );
}

final class Command {
  const Command({
    required this.target,
    required this.signal,
    required this.args,
    required this.props,
  });

  final String target;
  final String signal;
  final Object? args;
  final Object? props;

  factory Command.fromJson(Map<String, dynamic> json) => Command(
    target: _string(json['target']),
    signal: _string(json['signal']),
    args: json['args'],
    props: json['props'],
  );

  Object? argsWithId(String id) => argsWithMap({'id': id});

  Object? argsWithIsOn(bool isOn) => argsWithMap({'isOn': isOn});

  Object? argsWithValue(num value) => argsWithMap({'value': value});

  Object? argsWithMap(Map<String, Object?> extra) => <String, Object?>{
    if (args is Map) ...Map<String, Object?>.from(args as Map),
    ...extra,
  };
}

final class ComposerNode {
  const ComposerNode({
    required this.key,
    required this.onSubmit,
    required this.placeholder,
    required this.enabled,
    required this.activeModelLabel,
    required this.activeProviderIcon,
    required this.dictation,
    required this.activeContextLabel,
    required this.onClearContext,
  });

  final String key;
  final Command onSubmit;
  final String placeholder;
  final bool enabled;
  final String? activeModelLabel;
  final String? activeProviderIcon;
  final bool dictation;
  final String? activeContextLabel;
  final Command? onClearContext;

  factory ComposerNode.fromJson(Map<String, dynamic> json) => ComposerNode(
    key: _string(json['key']),
    onSubmit: Command.fromJson(_map(json['onSubmit'])),
    placeholder: _string(json['placeholder'], 'Message'),
    enabled: _bool(json['enabled'], true),
    activeModelLabel: _stringOrNull(json['activeModelLabel']),
    activeProviderIcon: _stringOrNull(json['activeProviderIcon']),
    dictation: _bool(json['dictation']),
    activeContextLabel: _stringOrNull(json['activeContextLabel']),
    onClearContext: json['onClearContext'] is Map
        ? Command.fromJson(_map(json['onClearContext']))
        : null,
  );
}

final class ConversationNode extends Node {
  const ConversationNode({
    required this.key,
    required this.messages,
    required this.composer,
    required this.waiting,
    required this.status,
    required this.error,
    required this.stop,
    required this.empty,
    required this.automationName,
  });

  @override
  String get kind => 'conversation';

  final String key;
  final List<MessageNode> messages;
  final ComposerNode composer;
  final Node? waiting;
  final String status;
  final ErrorLineNode? error;
  final ButtonNode? stop;
  final EmptyStateNode? empty;
  final String automationName;

  factory ConversationNode.fromJson(Map<String, dynamic> json) =>
      ConversationNode(
        key: _string(json['key']),
        messages: [
          for (final item in _list(json['messages']))
            MessageNode.fromJson(_map(item)),
        ],
        composer: ComposerNode.fromJson(_map(json['composer'])),
        waiting: json['waiting'] is Map
            ? Node.fromJson(_map(json['waiting']))
            : null,
        status: _string(json['status'], 'ready'),
        error: json['error'] is Map
            ? ErrorLineNode.fromJson(_map(json['error']))
            : null,
        stop: json['stop'] is Map
            ? ButtonNode.fromJson(_map(json['stop']))
            : null,
        empty: json['empty'] is Map
            ? EmptyStateNode.fromJson(_map(json['empty']))
            : null,
        automationName: _string(json['automationName']),
      );
}

final class DataTableNode extends Node {
  const DataTableNode({
    required this.title,
    required this.columns,
    required this.rows,
    required this.sourceNeuronUri,
    required this.from,
    required this.select,
  });

  @override
  String get kind => 'dataTable';

  final String title;
  final List<String> columns;
  final List<List<String>> rows;
  final String? sourceNeuronUri;
  final String from;
  final Command? select;

  factory DataTableNode.fromJson(Map<String, dynamic> json) => DataTableNode(
    title: _string(json['title']),
    columns: [for (final item in _list(json['columns'])) _string(item)],
    rows: [
      for (final item in _list(json['rows']))
        [for (final item1 in _list(item)) _string(item1)],
    ],
    sourceNeuronUri: _stringOrNull(json['sourceNeuronUri']),
    from: _string(json['from'], 'DigitalBrain'),
    select: json['select'] is Map
        ? Command.fromJson(_map(json['select']))
        : null,
  );
}

final class DiffCardNode extends Node {
  const DiffCardNode({
    required this.id,
    required this.repo,
    required this.targetBranch,
    required this.headSha,
    required this.filesChanged,
    required this.additions,
    required this.deletions,
    required this.files,
  });

  @override
  String get kind => 'diffCard';

  final String id;
  final String repo;
  final String targetBranch;
  final String headSha;
  final int filesChanged;
  final int additions;
  final int deletions;
  final List<DiffFileNode> files;

  factory DiffCardNode.fromJson(Map<String, dynamic> json) => DiffCardNode(
    id: _string(json['id']),
    repo: _string(json['repo']),
    targetBranch: _string(json['targetBranch']),
    headSha: _string(json['headSha']),
    filesChanged: _int(json['filesChanged']),
    additions: _int(json['additions']),
    deletions: _int(json['deletions']),
    files: [
      for (final item in _list(json['files']))
        DiffFileNode.fromJson(_map(item)),
    ],
  );
}

final class DiffCommentEntry {
  const DiffCommentEntry({
    required this.id,
    required this.filePath,
    required this.lineNumber,
    required this.author,
    required this.body,
  });

  final String id;
  final String filePath;
  final int lineNumber;
  final String author;
  final String body;

  factory DiffCommentEntry.fromJson(Map<String, dynamic> json) =>
      DiffCommentEntry(
        id: _string(json['id']),
        filePath: _string(json['filePath']),
        lineNumber: _int(json['lineNumber']),
        author: _string(json['author']),
        body: _string(json['body']),
      );
}

final class DiffDiagnosticEntry {
  const DiffDiagnosticEntry({
    required this.code,
    required this.message,
    required this.lineNumber,
    required this.severity,
  });

  final String code;
  final String message;
  final int lineNumber;
  final DiffDiagnosticSeverity severity;

  factory DiffDiagnosticEntry.fromJson(Map<String, dynamic> json) =>
      DiffDiagnosticEntry(
        code: _string(json['code']),
        message: _string(json['message']),
        lineNumber: _int(json['lineNumber']),
        severity: _enum(DiffDiagnosticSeverity.values, json['severity']),
      );
}

final class DiffFileEntry {
  const DiffFileEntry({
    required this.path,
    required this.changeKind,
    required this.additions,
    required this.deletions,
    required this.hunks,
    required this.diagnostics,
  });

  final String path;
  final DiffFileChangeKind changeKind;
  final int additions;
  final int deletions;
  final List<DiffHunkEntry> hunks;
  final List<DiffDiagnosticEntry>? diagnostics;

  factory DiffFileEntry.fromJson(Map<String, dynamic> json) => DiffFileEntry(
    path: _string(json['path']),
    changeKind: _enum(DiffFileChangeKind.values, json['changeKind']),
    additions: _int(json['additions']),
    deletions: _int(json['deletions']),
    hunks: [
      for (final item in _list(json['hunks']))
        DiffHunkEntry.fromJson(_map(item)),
    ],
    diagnostics: json['diagnostics'] == null
        ? null
        : [
            for (final item in _list(json['diagnostics']))
              DiffDiagnosticEntry.fromJson(_map(item)),
          ],
  );
}

final class DiffFileNode {
  const DiffFileNode({
    required this.path,
    required this.changeKind,
    required this.additions,
    required this.deletions,
    required this.hunks,
  });

  final String path;
  final String changeKind;
  final int additions;
  final int deletions;
  final List<DiffHunkNode> hunks;

  factory DiffFileNode.fromJson(Map<String, dynamic> json) => DiffFileNode(
    path: _string(json['path']),
    changeKind: _string(json['changeKind']),
    additions: _int(json['additions']),
    deletions: _int(json['deletions']),
    hunks: [
      for (final item in _list(json['hunks']))
        DiffHunkNode.fromJson(_map(item)),
    ],
  );
}

final class DiffHunkEntry {
  const DiffHunkEntry({required this.header, required this.lines});

  final String header;
  final List<DiffLineEntry> lines;

  factory DiffHunkEntry.fromJson(Map<String, dynamic> json) => DiffHunkEntry(
    header: _string(json['header']),
    lines: [
      for (final item in _list(json['lines']))
        DiffLineEntry.fromJson(_map(item)),
    ],
  );
}

final class DiffHunkNode {
  const DiffHunkNode({required this.header, required this.lines});

  final String header;
  final List<String> lines;

  factory DiffHunkNode.fromJson(Map<String, dynamic> json) => DiffHunkNode(
    header: _string(json['header']),
    lines: [for (final item in _list(json['lines'])) _string(item)],
  );
}

final class DiffLineEntry {
  const DiffLineEntry({
    required this.kind,
    required this.text,
    required this.oldLine,
    required this.newLine,
  });

  final DiffLineKind kind;
  final String text;
  final int? oldLine;
  final int? newLine;

  factory DiffLineEntry.fromJson(Map<String, dynamic> json) => DiffLineEntry(
    kind: _enum(DiffLineKind.values, json['kind']),
    text: _string(json['text']),
    oldLine: _intOrNull(json['oldLine']),
    newLine: _intOrNull(json['newLine']),
  );
}

final class DividerNode extends Node {
  const DividerNode({required this.label});

  @override
  String get kind => 'divider';

  final String? label;

  factory DividerNode.fromJson(Map<String, dynamic> json) =>
      DividerNode(label: _stringOrNull(json['label']));
}

final class DraftCardNode extends Node {
  const DraftCardNode({
    required this.id,
    required this.channel,
    required this.to,
    required this.body,
    required this.from,
    required this.subject,
    required this.status,
    required this.send,
    required this.discard,
  });

  @override
  String get kind => 'draftCard';

  final String id;
  final String channel;
  final String to;
  final String body;
  final String from;
  final String? subject;
  final String status;
  final ButtonNode? send;
  final ButtonNode? discard;

  factory DraftCardNode.fromJson(Map<String, dynamic> json) => DraftCardNode(
    id: _string(json['id']),
    channel: _string(json['channel']),
    to: _string(json['to']),
    body: _string(json['body']),
    from: _string(json['from']),
    subject: _stringOrNull(json['subject']),
    status: _string(json['status'], 'pending'),
    send: json['send'] is Map ? ButtonNode.fromJson(_map(json['send'])) : null,
    discard: json['discard'] is Map
        ? ButtonNode.fromJson(_map(json['discard']))
        : null,
  );
}

final class EmptyStateNode extends Node {
  const EmptyStateNode({
    required this.title,
    required this.body,
    required this.suggestions,
  });

  @override
  String get kind => 'emptyState';

  final String title;
  final String? body;
  final List<ButtonNode>? suggestions;

  factory EmptyStateNode.fromJson(Map<String, dynamic> json) => EmptyStateNode(
    title: _string(json['title']),
    body: _stringOrNull(json['body']),
    suggestions: json['suggestions'] == null
        ? null
        : [
            for (final item in _list(json['suggestions']))
              ButtonNode.fromJson(_map(item)),
          ],
  );
}

final class Entry {
  const Entry({
    required this.id,
    required this.title,
    required this.subtitle,
    required this.trailing,
  });

  final String id;
  final String title;
  final String? subtitle;
  final String? trailing;

  factory Entry.fromJson(Map<String, dynamic> json) => Entry(
    id: _string(json['id']),
    title: _string(json['title']),
    subtitle: _stringOrNull(json['subtitle']),
    trailing: _stringOrNull(json['trailing']),
  );
}

final class ErrorBoundaryNode extends Node {
  const ErrorBoundaryNode({
    required this.title,
    required this.message,
    required this.detail,
    required this.retry,
    required this.automationName,
  });

  @override
  String get kind => 'errorBoundary';

  final String title;
  final String message;
  final String? detail;
  final ButtonNode? retry;
  final String automationName;

  factory ErrorBoundaryNode.fromJson(Map<String, dynamic> json) =>
      ErrorBoundaryNode(
        title: _string(json['title']),
        message: _string(json['message']),
        detail: _stringOrNull(json['detail']),
        retry: json['retry'] is Map
            ? ButtonNode.fromJson(_map(json['retry']))
            : null,
        automationName: _string(json['automationName']),
      );
}

final class ErrorLineNode extends Node {
  const ErrorLineNode({
    required this.what,
    required this.detail,
    required this.action,
  });

  @override
  String get kind => 'errorLine';

  final String what;
  final String? detail;
  final ButtonNode? action;

  factory ErrorLineNode.fromJson(Map<String, dynamic> json) => ErrorLineNode(
    what: _string(json['what']),
    detail: _stringOrNull(json['detail']),
    action: json['action'] is Map
        ? ButtonNode.fromJson(_map(json['action']))
        : null,
  );
}

final class ExpanderProps {
  const ExpanderProps({
    required this.isEnabled,
    required this.automationName,
    required this.header,
    required this.children,
  });

  final bool isEnabled;
  final String? automationName;
  final String header;
  final List<Node> children;

  factory ExpanderProps.fromJson(Map<String, dynamic> json) => ExpanderProps(
    isEnabled: _bool(json['isEnabled'], true),
    automationName: _stringOrNull(json['automationName']),
    header: _string(json['header']),
    children: [
      for (final item in _list(json['children'])) Node.fromJson(_map(item)),
    ],
  );
}

final class ExpanderViewNode extends Node {
  const ExpanderViewNode({required this.key, required this.isExpanded});

  @override
  String get kind => 'expanderView';

  final String key;
  final bool isExpanded;

  factory ExpanderViewNode.fromJson(Map<String, dynamic> json) =>
      ExpanderViewNode(
        key: _string(json['key']),
        isExpanded: _bool(json['isExpanded']),
      );
}

final class FieldNode extends Node {
  const FieldNode({
    required this.key,
    required this.name,
    required this.fieldKind,
    required this.placeholder,
    required this.onSubmit,
    required this.automationName,
  });

  @override
  String get kind => 'field';

  final String key;
  final String name;
  final FieldKind fieldKind;
  final String? placeholder;
  final Command? onSubmit;
  final String automationName;

  factory FieldNode.fromJson(Map<String, dynamic> json) => FieldNode(
    key: _string(json['key']),
    name: _string(json['name']),
    fieldKind: _enum(FieldKind.values, json['fieldKind']),
    placeholder: _stringOrNull(json['placeholder']),
    onSubmit: json['onSubmit'] is Map
        ? Command.fromJson(_map(json['onSubmit']))
        : null,
    automationName: _string(json['automationName']),
  );
}

final class FormInput {
  const FormInput({
    required this.key,
    required this.label,
    required this.kind,
    required this.value,
    required this.placeholder,
    required this.maxLength,
    required this.isReadOnly,
  });

  final String key;
  final String label;
  final FormFieldKind kind;
  final String? value;
  final String? placeholder;
  final int? maxLength;
  final bool isReadOnly;

  factory FormInput.fromJson(Map<String, dynamic> json) => FormInput(
    key: _string(json['key']),
    label: _string(json['label']),
    kind: _enum(FormFieldKind.values, json['kind']),
    value: _stringOrNull(json['value']),
    placeholder: _stringOrNull(json['placeholder']),
    maxLength: _intOrNull(json['maxLength']),
    isReadOnly: _bool(json['isReadOnly']),
  );
}

final class FormProps {
  const FormProps({
    required this.isEnabled,
    required this.automationName,
    required this.fields,
    required this.submitLabel,
    required this.onSubmit,
  });

  final bool isEnabled;
  final String? automationName;
  final List<FormInput> fields;
  final String submitLabel;
  final Command? onSubmit;

  factory FormProps.fromJson(Map<String, dynamic> json) => FormProps(
    isEnabled: _bool(json['isEnabled'], true),
    automationName: _stringOrNull(json['automationName']),
    fields: [
      for (final item in _list(json['fields'])) FormInput.fromJson(_map(item)),
    ],
    submitLabel: _string(json['submitLabel'], 'Submit'),
    onSubmit: json['onSubmit'] is Map
        ? Command.fromJson(_map(json['onSubmit']))
        : null,
  );
}

final class FormValue {
  const FormValue({required this.key, required this.value});

  final String key;
  final String value;

  factory FormValue.fromJson(Map<String, dynamic> json) =>
      FormValue(key: _string(json['key']), value: _string(json['value']));
}

final class FormViewNode extends Node {
  const FormViewNode({required this.key, required this.values});

  @override
  String get kind => 'formView';

  final String key;
  final List<FormValue> values;

  factory FormViewNode.fromJson(Map<String, dynamic> json) => FormViewNode(
    key: _string(json['key']),
    values: [
      for (final item in _list(json['values'])) FormValue.fromJson(_map(item)),
    ],
  );
}

final class GridNode extends Node {
  const GridNode({
    required this.columns,
    required this.children,
    required this.gap,
  });

  @override
  String get kind => 'grid';

  final int columns;
  final List<Node> children;
  final double gap;

  factory GridNode.fromJson(Map<String, dynamic> json) => GridNode(
    columns: _int(json['columns']),
    children: [
      for (final item in _list(json['children'])) Node.fromJson(_map(item)),
    ],
    gap: _double(json['gap'], 12.0),
  );
}

final class HeadingNode extends Node {
  const HeadingNode({
    required this.value,
    required this.level,
    required this.subtitle,
  });

  @override
  String get kind => 'heading';

  final String value;
  final int level;
  final String? subtitle;

  factory HeadingNode.fromJson(Map<String, dynamic> json) => HeadingNode(
    value: _string(json['value']),
    level: _int(json['level'], 2),
    subtitle: _stringOrNull(json['subtitle']),
  );
}

final class IconButtonNode extends Node {
  const IconButtonNode({
    required this.key,
    required this.icon,
    required this.tooltip,
    required this.command,
    required this.intent,
    required this.enabled,
    required this.visible,
    required this.automationName,
    required this.style,
  });

  @override
  String get kind => 'iconButton';

  final String key;
  final String icon;
  final String tooltip;
  final Command? command;
  final IntentNode? intent;
  final bool enabled;
  final bool visible;
  final String automationName;
  final Object? style;

  factory IconButtonNode.fromJson(Map<String, dynamic> json) => IconButtonNode(
    key: _string(json['key']),
    icon: _string(json['icon']),
    tooltip: _string(json['tooltip']),
    command: json['command'] is Map
        ? Command.fromJson(_map(json['command']))
        : null,
    intent: json['intent'] is Map
        ? IntentNode.fromJson(_map(json['intent']))
        : null,
    enabled: _bool(json['enabled'], true),
    visible: _bool(json['visible'], true),
    automationName: _string(json['automationName']),
    style: json['style'],
  );
}

final class ImageNode extends Node {
  const ImageNode({
    required this.url,
    required this.caption,
    required this.height,
    required this.fit,
  });

  @override
  String get kind => 'image';

  final String url;
  final String caption;
  final double height;
  final ImageFit fit;

  factory ImageNode.fromJson(Map<String, dynamic> json) => ImageNode(
    url: _string(json['url']),
    caption: _string(json['caption']),
    height: _double(json['height'], 320.0),
    fit: _enum(ImageFit.values, json['fit']),
  );
}

final class InfoBarNode extends Node {
  const InfoBarNode({
    required this.title,
    required this.message,
    required this.tone,
    required this.action,
    required this.close,
    required this.key,
    required this.automationName,
  });

  @override
  String get kind => 'infoBar';

  final String title;
  final String message;
  final String tone;
  final ButtonNode? action;
  final Command? close;
  final String key;
  final String automationName;

  factory InfoBarNode.fromJson(Map<String, dynamic> json) => InfoBarNode(
    title: _string(json['title']),
    message: _string(json['message']),
    tone: _string(json['tone'], 'neutral'),
    action: json['action'] is Map
        ? ButtonNode.fromJson(_map(json['action']))
        : null,
    close: json['close'] is Map ? Command.fromJson(_map(json['close'])) : null,
    key: _string(json['key']),
    automationName: _string(json['automationName']),
  );
}

final class IntentNode extends Node {
  const IntentNode({required this.intentKind, required this.arg});

  @override
  String get kind => 'intent';

  final IntentKind intentKind;
  final String? arg;

  factory IntentNode.fromJson(Map<String, dynamic> json) => IntentNode(
    intentKind: _enum(IntentKind.values, json['intentKind']),
    arg: _stringOrNull(json['arg']),
  );
}

final class JobCardNode extends Node {
  const JobCardNode({
    required this.title,
    required this.steps,
    required this.progress,
    required this.status,
    required this.resultText,
    required this.cancel,
    required this.openArtifact,
  });

  @override
  String get kind => 'jobCard';

  final String title;
  final List<JobStepNode> steps;
  final double progress;
  final String status;
  final String? resultText;
  final ButtonNode? cancel;
  final ButtonNode? openArtifact;

  factory JobCardNode.fromJson(Map<String, dynamic> json) => JobCardNode(
    title: _string(json['title']),
    steps: [
      for (final item in _list(json['steps'])) JobStepNode.fromJson(_map(item)),
    ],
    progress: _double(json['progress']),
    status: _string(json['status'], 'running'),
    resultText: _stringOrNull(json['resultText']),
    cancel: json['cancel'] is Map
        ? ButtonNode.fromJson(_map(json['cancel']))
        : null,
    openArtifact: json['openArtifact'] is Map
        ? ButtonNode.fromJson(_map(json['openArtifact']))
        : null,
  );
}

final class JobStepNode {
  const JobStepNode({
    required this.label,
    required this.status,
    required this.detail,
  });

  final String label;
  final String status;
  final String? detail;

  factory JobStepNode.fromJson(Map<String, dynamic> json) => JobStepNode(
    label: _string(json['label']),
    status: _string(json['status'], 'waiting'),
    detail: _stringOrNull(json['detail']),
  );
}

final class JsonTreeNode extends Node {
  const JsonTreeNode({required this.title, required this.json});

  @override
  String get kind => 'jsonTree';

  final String title;
  final String json;

  factory JsonTreeNode.fromJson(Map<String, dynamic> json) =>
      JsonTreeNode(title: _string(json['title']), json: _string(json['json']));
}

final class KanbanCardItem {
  const KanbanCardItem({
    required this.id,
    required this.columnId,
    required this.title,
    required this.subtitle,
    required this.tag,
    required this.assignee,
  });

  final String id;
  final String columnId;
  final String title;
  final String? subtitle;
  final String? tag;
  final String? assignee;

  factory KanbanCardItem.fromJson(Map<String, dynamic> json) => KanbanCardItem(
    id: _string(json['id']),
    columnId: _string(json['columnId']),
    title: _string(json['title']),
    subtitle: _stringOrNull(json['subtitle']),
    tag: _stringOrNull(json['tag']),
    assignee: _stringOrNull(json['assignee']),
  );
}

final class KanbanColumnItem {
  const KanbanColumnItem({
    required this.id,
    required this.title,
    required this.icon,
    required this.wipLimit,
  });

  final String id;
  final String title;
  final String? icon;
  final int? wipLimit;

  factory KanbanColumnItem.fromJson(Map<String, dynamic> json) =>
      KanbanColumnItem(
        id: _string(json['id']),
        title: _string(json['title']),
        icon: _stringOrNull(json['icon']),
        wipLimit: _intOrNull(json['wipLimit']),
      );
}

final class KanbanProps {
  const KanbanProps({
    required this.isEnabled,
    required this.automationName,
    required this.title,
    required this.columns,
    required this.cards,
    required this.selectedCardId,
  });

  final bool isEnabled;
  final String? automationName;
  final String title;
  final List<KanbanColumnItem> columns;
  final List<KanbanCardItem> cards;
  final String? selectedCardId;

  factory KanbanProps.fromJson(Map<String, dynamic> json) => KanbanProps(
    isEnabled: _bool(json['isEnabled'], true),
    automationName: _stringOrNull(json['automationName']),
    title: _string(json['title']),
    columns: [
      for (final item in _list(json['columns']))
        KanbanColumnItem.fromJson(_map(item)),
    ],
    cards: [
      for (final item in _list(json['cards']))
        KanbanCardItem.fromJson(_map(item)),
    ],
    selectedCardId: _stringOrNull(json['selectedCardId']),
  );
}

final class KanbanViewNode extends Node {
  const KanbanViewNode({required this.key, required this.selectedCardId});

  @override
  String get kind => 'kanbanView';

  final String key;
  final String? selectedCardId;

  factory KanbanViewNode.fromJson(Map<String, dynamic> json) => KanbanViewNode(
    key: _string(json['key']),
    selectedCardId: _stringOrNull(json['selectedCardId']),
  );
}

final class KeyCapNode extends Node {
  const KeyCapNode({required this.keys, required this.flat});

  @override
  String get kind => 'keyCap';

  final String keys;
  final bool flat;

  factory KeyCapNode.fromJson(Map<String, dynamic> json) =>
      KeyCapNode(keys: _string(json['keys']), flat: _bool(json['flat']));
}

final class ListBoxItem {
  const ListBoxItem({
    required this.id,
    required this.title,
    required this.subtitle,
    required this.group,
    required this.icon,
    required this.badge,
    required this.badgeTone,
  });

  final String id;
  final String title;
  final String? subtitle;
  final String? group;
  final String? icon;
  final String? badge;
  final String? badgeTone;

  factory ListBoxItem.fromJson(Map<String, dynamic> json) => ListBoxItem(
    id: _string(json['id']),
    title: _string(json['title']),
    subtitle: _stringOrNull(json['subtitle']),
    group: _stringOrNull(json['group']),
    icon: _stringOrNull(json['icon']),
    badge: _stringOrNull(json['badge']),
    badgeTone: _stringOrNull(json['badgeTone']),
  );
}

final class ListBoxProps {
  const ListBoxProps({
    required this.isEnabled,
    required this.automationName,
    required this.items,
    required this.selectionMode,
    required this.selectedId,
    required this.onSelect,
    required this.showAppIcons,
  });

  final bool isEnabled;
  final String? automationName;
  final List<ListBoxItem> items;
  final ListSelectionMode selectionMode;
  final String? selectedId;
  final Command? onSelect;
  final bool showAppIcons;

  factory ListBoxProps.fromJson(Map<String, dynamic> json) => ListBoxProps(
    isEnabled: _bool(json['isEnabled'], true),
    automationName: _stringOrNull(json['automationName']),
    items: [
      for (final item in _list(json['items'])) ListBoxItem.fromJson(_map(item)),
    ],
    selectionMode: _enum(ListSelectionMode.values, json['selectionMode']),
    selectedId: _stringOrNull(json['selectedId']),
    onSelect: json['onSelect'] is Map
        ? Command.fromJson(_map(json['onSelect']))
        : null,
    showAppIcons: _bool(json['showAppIcons']),
  );
}

final class ListBoxViewNode extends Node {
  const ListBoxViewNode({required this.key, required this.selectedId});

  @override
  String get kind => 'listBoxView';

  final String key;
  final String? selectedId;

  factory ListBoxViewNode.fromJson(Map<String, dynamic> json) =>
      ListBoxViewNode(
        key: _string(json['key']),
        selectedId: _stringOrNull(json['selectedId']),
      );
}

final class LiveChartProps {
  const LiveChartProps({
    required this.isEnabled,
    required this.automationName,
    required this.title,
    required this.kind,
  });

  final bool isEnabled;
  final String? automationName;
  final String title;
  final String kind;

  factory LiveChartProps.fromJson(Map<String, dynamic> json) => LiveChartProps(
    isEnabled: _bool(json['isEnabled'], true),
    automationName: _stringOrNull(json['automationName']),
    title: _string(json['title']),
    kind: _string(json['kind'], 'bar'),
  );
}

final class LiveChartViewNode extends Node {
  const LiveChartViewNode({
    required this.key,
    required this.version,
    required this.points,
  });

  @override
  String get kind => 'liveChartView';

  final String key;
  final int version;
  final List<ChartPointNode> points;

  factory LiveChartViewNode.fromJson(Map<String, dynamic> json) =>
      LiveChartViewNode(
        key: _string(json['key']),
        version: _int(json['version']),
        points: [
          for (final item in _list(json['points']))
            ChartPointNode.fromJson(_map(item)),
        ],
      );
}

final class LottieNode extends Node {
  const LottieNode({
    required this.asset,
    required this.width,
    required this.height,
    required this.loop,
    required this.autoplay,
    required this.speed,
    required this.fallbackIcon,
    required this.automationName,
  });

  @override
  String get kind => 'lottie';

  final String asset;
  final double width;
  final double height;
  final bool loop;
  final bool autoplay;
  final double speed;
  final String? fallbackIcon;
  final String automationName;

  factory LottieNode.fromJson(Map<String, dynamic> json) => LottieNode(
    asset: _string(json['asset']),
    width: _double(json['width'], 48.0),
    height: _double(json['height'], 48.0),
    loop: _bool(json['loop'], true),
    autoplay: _bool(json['autoplay'], true),
    speed: _double(json['speed'], 1.0),
    fallbackIcon: _stringOrNull(json['fallbackIcon']),
    automationName: _string(json['automationName']),
  );
}

final class MarkdownNode extends Node {
  const MarkdownNode({required this.value});

  @override
  String get kind => 'markdown';

  final String value;

  factory MarkdownNode.fromJson(Map<String, dynamic> json) =>
      MarkdownNode(value: _string(json['value']));
}

final class MasterDetailNode extends Node {
  const MasterDetailNode({
    required this.key,
    required this.title,
    required this.master,
    required this.detail,
    required this.subtitle,
    required this.headerActions,
    required this.banner,
    required this.masterWidth,
    required this.automationName,
  });

  @override
  String get kind => 'masterDetail';

  final String key;
  final String title;
  final Node master;
  final Node detail;
  final String? subtitle;
  final Node? headerActions;
  final Node? banner;
  final double masterWidth;
  final String automationName;

  factory MasterDetailNode.fromJson(Map<String, dynamic> json) =>
      MasterDetailNode(
        key: _string(json['key']),
        title: _string(json['title']),
        master: Node.fromJson(_map(json['master'])),
        detail: Node.fromJson(_map(json['detail'])),
        subtitle: _stringOrNull(json['subtitle']),
        headerActions: json['headerActions'] is Map
            ? Node.fromJson(_map(json['headerActions']))
            : null,
        banner: json['banner'] is Map
            ? Node.fromJson(_map(json['banner']))
            : null,
        masterWidth: _double(json['masterWidth'], 340.0),
        automationName: _string(json['automationName']),
      );
}

final class MasteryBadgeNode extends Node {
  const MasteryBadgeNode({
    required this.label,
    required this.passRate,
    required this.ece,
    required this.state,
    required this.bddPassed,
    required this.bddTotal,
    required this.automationName,
  });

  @override
  String get kind => 'masteryBadge';

  final String label;
  final double passRate;
  final double ece;
  final String state;
  final int bddPassed;
  final int bddTotal;
  final String automationName;

  factory MasteryBadgeNode.fromJson(Map<String, dynamic> json) =>
      MasteryBadgeNode(
        label: _string(json['label']),
        passRate: _double(json['passRate']),
        ece: _double(json['ece']),
        state: _string(json['state'], 'pending'),
        bddPassed: _int(json['bddPassed']),
        bddTotal: _int(json['bddTotal']),
        automationName: _string(json['automationName']),
      );
}

final class MessageNode {
  const MessageNode({
    required this.id,
    required this.role,
    required this.text,
    required this.cards,
    required this.activities,
    required this.status,
    required this.model,
    required this.retry,
    required this.modelLabel,
    required this.providerIcon,
    required this.error,
    required this.sender,
    required this.attachments,
  });

  final String id;
  final String role;
  final String text;
  final List<Node>? cards;
  final List<ActivityNode>? activities;
  final String status;
  final String? model;
  final ButtonNode? retry;
  final String? modelLabel;
  final String? providerIcon;
  final ErrorLineNode? error;
  final SenderIdentity? sender;
  final List<AttachmentNode>? attachments;

  factory MessageNode.fromJson(Map<String, dynamic> json) => MessageNode(
    id: _string(json['id']),
    role: _string(json['role']),
    text: _string(json['text']),
    cards: json['cards'] == null
        ? null
        : [for (final item in _list(json['cards'])) Node.fromJson(_map(item))],
    activities: json['activities'] == null
        ? null
        : [
            for (final item in _list(json['activities']))
              ActivityNode.fromJson(_map(item)),
          ],
    status: _string(json['status'], 'completed'),
    model: _stringOrNull(json['model']),
    retry: json['retry'] is Map
        ? ButtonNode.fromJson(_map(json['retry']))
        : null,
    modelLabel: _stringOrNull(json['modelLabel']),
    providerIcon: _stringOrNull(json['providerIcon']),
    error: json['error'] is Map
        ? ErrorLineNode.fromJson(_map(json['error']))
        : null,
    sender: json['sender'] is Map
        ? SenderIdentity.fromJson(_map(json['sender']))
        : null,
    attachments: json['attachments'] == null
        ? null
        : [
            for (final item in _list(json['attachments']))
              AttachmentNode.fromJson(_map(item)),
          ],
  );
}

final class MetricTileNode extends Node {
  const MetricTileNode({
    required this.id,
    required this.appId,
    required this.title,
    required this.value,
    required this.delta,
    required this.deltaTone,
    required this.statusLabel,
    required this.statusTone,
    required this.sparkline,
    required this.threshold,
    required this.actions,
  });

  @override
  String get kind => 'metricTile';

  final String id;
  final String appId;
  final String title;
  final String value;
  final String? delta;
  final String deltaTone;
  final String? statusLabel;
  final String statusTone;
  final List<double>? sparkline;
  final double? threshold;
  final List<ButtonNode>? actions;

  factory MetricTileNode.fromJson(Map<String, dynamic> json) => MetricTileNode(
    id: _string(json['id']),
    appId: _string(json['appId']),
    title: _string(json['title']),
    value: _string(json['value']),
    delta: _stringOrNull(json['delta']),
    deltaTone: _string(json['deltaTone'], 'neutral'),
    statusLabel: _stringOrNull(json['statusLabel']),
    statusTone: _string(json['statusTone'], 'neutral'),
    sparkline: json['sparkline'] == null
        ? null
        : [for (final item in _list(json['sparkline'])) _double(item)],
    threshold: _doubleOrNull(json['threshold']),
    actions: json['actions'] == null
        ? null
        : [
            for (final item in _list(json['actions']))
              ButtonNode.fromJson(_map(item)),
          ],
  );
}

final class ModelChoice {
  const ModelChoice({
    required this.id,
    required this.label,
    required this.section,
    required this.icon,
    required this.abilities,
    required this.available,
    required this.note,
    required this.progress,
  });

  final String id;
  final String label;
  final String section;
  final String? icon;
  final List<String>? abilities;
  final bool available;
  final String? note;
  final double? progress;

  factory ModelChoice.fromJson(Map<String, dynamic> json) => ModelChoice(
    id: _string(json['id']),
    label: _string(json['label']),
    section: _string(json['section']),
    icon: _stringOrNull(json['icon']),
    abilities: json['abilities'] == null
        ? null
        : [for (final item in _list(json['abilities'])) _string(item)],
    available: _bool(json['available'], true),
    note: _stringOrNull(json['note']),
    progress: _doubleOrNull(json['progress']),
  );
}

final class ModelSelectNode {
  const ModelSelectNode({required this.key, required this.onSubmit});

  final String key;
  final Command onSubmit;

  factory ModelSelectNode.fromJson(Map<String, dynamic> json) =>
      ModelSelectNode(
        key: _string(json['key']),
        onSubmit: Command.fromJson(_map(json['onSubmit'])),
      );
}

final class NavItemNode extends Node {
  const NavItemNode({
    required this.key,
    required this.label,
    required this.icon,
    required this.action,
    required this.selected,
    required this.badge,
    required this.command,
    required this.subtitle,
    required this.automationName,
  });

  @override
  String get kind => 'navItem';

  final String key;
  final String label;
  final String icon;
  final String action;
  final bool selected;
  final String? badge;
  final Command? command;
  final String? subtitle;
  final String automationName;

  factory NavItemNode.fromJson(Map<String, dynamic> json) => NavItemNode(
    key: _string(json['key']),
    label: _string(json['label']),
    icon: _string(json['icon']),
    action: _string(json['action']),
    selected: _bool(json['selected']),
    badge: _stringOrNull(json['badge']),
    command: json['command'] is Map
        ? Command.fromJson(_map(json['command']))
        : null,
    subtitle: _stringOrNull(json['subtitle']),
    automationName: _string(json['automationName']),
  );
}

final class NeuronRefNode extends Node {
  const NeuronRefNode({
    required this.refKind,
    required this.neuronUri,
    required this.props,
    required this.neuronType,
  });

  @override
  String get kind => 'neuronRef';

  final String refKind;
  final String neuronUri;
  final Object? props;
  final String? neuronType;

  factory NeuronRefNode.fromJson(Map<String, dynamic> json) => NeuronRefNode(
    refKind: _string(json['refKind']),
    neuronUri: _string(json['neuronUri']),
    props: json['props'],
    neuronType: _stringOrNull(json['neuronType']),
  );
}

final class ProgressNode extends Node {
  const ProgressNode({
    required this.label,
    required this.value,
    required this.detail,
    required this.isIndeterminate,
    required this.showError,
    required this.ring,
  });

  @override
  String get kind => 'progress';

  final String label;
  final double value;
  final String? detail;
  final bool isIndeterminate;
  final bool showError;
  final bool ring;

  factory ProgressNode.fromJson(Map<String, dynamic> json) => ProgressNode(
    label: _string(json['label']),
    value: _double(json['value']),
    detail: _stringOrNull(json['detail']),
    isIndeterminate: _bool(json['isIndeterminate']),
    showError: _bool(json['showError']),
    ring: _bool(json['ring']),
  );
}

final class QueryTableColumn {
  const QueryTableColumn({required this.id, required this.title});

  final String id;
  final String title;

  factory QueryTableColumn.fromJson(Map<String, dynamic> json) =>
      QueryTableColumn(id: _string(json['id']), title: _string(json['title']));
}

final class QueryTableProps {
  const QueryTableProps({
    required this.isEnabled,
    required this.automationName,
    required this.title,
    required this.columns,
    required this.sourceAddress,
    required this.rows,
    required this.selectedRowId,
  });

  final bool isEnabled;
  final String? automationName;
  final String title;
  final List<QueryTableColumn> columns;
  final String? sourceAddress;
  final List<QueryTableRow>? rows;
  final String? selectedRowId;

  factory QueryTableProps.fromJson(Map<String, dynamic> json) =>
      QueryTableProps(
        isEnabled: _bool(json['isEnabled'], true),
        automationName: _stringOrNull(json['automationName']),
        title: _string(json['title']),
        columns: [
          for (final item in _list(json['columns']))
            QueryTableColumn.fromJson(_map(item)),
        ],
        sourceAddress: _stringOrNull(json['sourceAddress']),
        rows: json['rows'] == null
            ? null
            : [
                for (final item in _list(json['rows']))
                  QueryTableRow.fromJson(_map(item)),
              ],
        selectedRowId: _stringOrNull(json['selectedRowId']),
      );
}

final class QueryTableRow {
  const QueryTableRow({required this.id, required this.cells});

  final String id;
  final List<String> cells;

  factory QueryTableRow.fromJson(Map<String, dynamic> json) => QueryTableRow(
    id: _string(json['id']),
    cells: [for (final item in _list(json['cells'])) _string(item)],
  );
}

final class QueryTableViewNode extends Node {
  const QueryTableViewNode({
    required this.key,
    required this.filter,
    required this.sortBy,
    required this.descending,
    required this.page,
    required this.pageSize,
    required this.total,
    required this.loaded,
    required this.columnIds,
    required this.rows,
    required this.error,
    required this.selectedRowId,
  });

  @override
  String get kind => 'queryTableView';

  final String key;
  final String filter;
  final String? sortBy;
  final bool descending;
  final int page;
  final int pageSize;
  final int total;
  final bool loaded;
  final List<String> columnIds;
  final List<List<String>> rows;
  final String? error;
  final String? selectedRowId;

  factory QueryTableViewNode.fromJson(Map<String, dynamic> json) =>
      QueryTableViewNode(
        key: _string(json['key']),
        filter: _string(json['filter']),
        sortBy: _stringOrNull(json['sortBy']),
        descending: _bool(json['descending']),
        page: _int(json['page']),
        pageSize: _int(json['pageSize']),
        total: _int(json['total']),
        loaded: _bool(json['loaded']),
        columnIds: [for (final item in _list(json['columnIds'])) _string(item)],
        rows: [
          for (final item in _list(json['rows']))
            [for (final item1 in _list(item)) _string(item1)],
        ],
        error: _stringOrNull(json['error']),
        selectedRowId: _stringOrNull(json['selectedRowId']),
      );
}

final class RecordCardNode extends Node {
  const RecordCardNode({
    required this.objectLabel,
    required this.name,
    required this.fields,
    required this.subtitle,
    required this.linkLabel,
    required this.open,
  });

  @override
  String get kind => 'recordCard';

  final String objectLabel;
  final String name;
  final List<RecordFieldNode> fields;
  final String? subtitle;
  final String linkLabel;
  final ButtonNode? open;

  factory RecordCardNode.fromJson(Map<String, dynamic> json) => RecordCardNode(
    objectLabel: _string(json['objectLabel']),
    name: _string(json['name']),
    fields: [
      for (final item in _list(json['fields']))
        RecordFieldNode.fromJson(_map(item)),
    ],
    subtitle: _stringOrNull(json['subtitle']),
    linkLabel: _string(json['linkLabel'], 'Open Neuron'),
    open: json['open'] is Map ? ButtonNode.fromJson(_map(json['open'])) : null,
  );
}

final class RecordFieldNode {
  const RecordFieldNode({
    required this.label,
    required this.value,
    required this.warn,
  });

  final String label;
  final String value;
  final bool warn;

  factory RecordFieldNode.fromJson(Map<String, dynamic> json) =>
      RecordFieldNode(
        label: _string(json['label']),
        value: _string(json['value']),
        warn: _bool(json['warn']),
      );
}

final class Resolve {
  const Resolve({required this.planId});

  final String planId;

  factory Resolve.fromJson(Map<String, dynamic> json) =>
      Resolve(planId: _string(json['planId']));
}

final class RowNode extends Node {
  const RowNode({
    required this.children,
    required this.gap,
    required this.padding,
    required this.extents,
  });

  @override
  String get kind => 'row';

  final List<Node> children;
  final double gap;
  final double padding;
  final List<double>? extents;

  factory RowNode.fromJson(Map<String, dynamic> json) => RowNode(
    children: [
      for (final item in _list(json['children'])) Node.fromJson(_map(item)),
    ],
    gap: _double(json['gap']),
    padding: _double(json['padding']),
    extents: json['extents'] == null
        ? null
        : [for (final item in _list(json['extents'])) _double(item)],
  );
}

final class SearchBoxProps {
  const SearchBoxProps({
    required this.isEnabled,
    required this.automationName,
    required this.placeholder,
    required this.value,
    required this.onSearch,
  });

  final bool isEnabled;
  final String? automationName;
  final String placeholder;
  final String? value;
  final Command? onSearch;

  factory SearchBoxProps.fromJson(Map<String, dynamic> json) => SearchBoxProps(
    isEnabled: _bool(json['isEnabled'], true),
    automationName: _stringOrNull(json['automationName']),
    placeholder: _string(json['placeholder'], 'Search…'),
    value: _stringOrNull(json['value']),
    onSearch: json['onSearch'] is Map
        ? Command.fromJson(_map(json['onSearch']))
        : null,
  );
}

final class SearchBoxViewNode extends Node {
  const SearchBoxViewNode({required this.key, required this.query});

  @override
  String get kind => 'searchBoxView';

  final String key;
  final String query;

  factory SearchBoxViewNode.fromJson(Map<String, dynamic> json) =>
      SearchBoxViewNode(
        key: _string(json['key']),
        query: _string(json['query']),
      );
}

final class SecretCardNode extends Node {
  const SecretCardNode({
    required this.name,
    required this.why,
    required this.savedIn,
    required this.status,
    required this.enter,
    required this.skip,
  });

  @override
  String get kind => 'secretCard';

  final String name;
  final String why;
  final String savedIn;
  final String status;
  final ButtonNode? enter;
  final ButtonNode? skip;

  factory SecretCardNode.fromJson(Map<String, dynamic> json) => SecretCardNode(
    name: _string(json['name']),
    why: _string(json['why']),
    savedIn: _string(json['savedIn'], 'Variables and secrets'),
    status: _string(json['status'], 'pending'),
    enter: json['enter'] is Map
        ? ButtonNode.fromJson(_map(json['enter']))
        : null,
    skip: json['skip'] is Map ? ButtonNode.fromJson(_map(json['skip'])) : null,
  );
}

final class SenderIdentity {
  const SenderIdentity({
    required this.accountId,
    required this.displayName,
    required this.kind,
    required this.roomScoped,
  });

  final String accountId;
  final String displayName;
  final SenderKind kind;
  final bool roomScoped;

  factory SenderIdentity.fromJson(Map<String, dynamic> json) => SenderIdentity(
    accountId: _string(json['accountId']),
    displayName: _string(json['displayName']),
    kind: _enum(SenderKind.values, json['kind']),
    roomScoped: _bool(json['roomScoped']),
  );
}

final class SettingRowNode extends Node {
  const SettingRowNode({
    required this.key,
    required this.label,
    required this.help,
    required this.control,
    required this.below,
    required this.icon,
    required this.tag,
    required this.automationName,
  });

  @override
  String get kind => 'settingRow';

  final String key;
  final String label;
  final String? help;
  final Node? control;
  final Node? below;
  final String? icon;
  final String? tag;
  final String automationName;

  factory SettingRowNode.fromJson(Map<String, dynamic> json) => SettingRowNode(
    key: _string(json['key']),
    label: _string(json['label']),
    help: _stringOrNull(json['help']),
    control: json['control'] is Map
        ? Node.fromJson(_map(json['control']))
        : null,
    below: json['below'] is Map ? Node.fromJson(_map(json['below'])) : null,
    icon: _stringOrNull(json['icon']),
    tag: _stringOrNull(json['tag']),
    automationName: _string(json['automationName']),
  );
}

final class SettingsPageNode extends Node {
  const SettingsPageNode({
    required this.key,
    required this.title,
    required this.sections,
    required this.line,
    required this.backLabel,
    required this.back,
    required this.meta,
    required this.trailing,
    required this.danger,
    required this.automationName,
  });

  @override
  String get kind => 'settingsPage';

  final String key;
  final String title;
  final List<Node> sections;
  final String? line;
  final String? backLabel;
  final Command? back;
  final Node? meta;
  final Node? trailing;
  final bool danger;
  final String automationName;

  factory SettingsPageNode.fromJson(Map<String, dynamic> json) =>
      SettingsPageNode(
        key: _string(json['key']),
        title: _string(json['title']),
        sections: [
          for (final item in _list(json['sections'])) Node.fromJson(_map(item)),
        ],
        line: _stringOrNull(json['line']),
        backLabel: _stringOrNull(json['backLabel']),
        back: json['back'] is Map ? Command.fromJson(_map(json['back'])) : null,
        meta: json['meta'] is Map ? Node.fromJson(_map(json['meta'])) : null,
        trailing: json['trailing'] is Map
            ? Node.fromJson(_map(json['trailing']))
            : null,
        danger: _bool(json['danger']),
        automationName: _string(json['automationName']),
      );
}

final class SettingsSectionNode extends Node {
  const SettingsSectionNode({
    required this.key,
    required this.label,
    required this.children,
    required this.trailing,
    required this.description,
    required this.flat,
    required this.automationName,
  });

  @override
  String get kind => 'settingsSection';

  final String key;
  final String label;
  final List<Node> children;
  final Node? trailing;
  final String? description;
  final bool flat;
  final String automationName;

  factory SettingsSectionNode.fromJson(Map<String, dynamic> json) =>
      SettingsSectionNode(
        key: _string(json['key']),
        label: _string(json['label']),
        children: [
          for (final item in _list(json['children'])) Node.fromJson(_map(item)),
        ],
        trailing: json['trailing'] is Map
            ? Node.fromJson(_map(json['trailing']))
            : null,
        description: _stringOrNull(json['description']),
        flat: _bool(json['flat']),
        automationName: _string(json['automationName']),
      );
}

final class SliderProps {
  const SliderProps({
    required this.isEnabled,
    required this.automationName,
    required this.label,
    required this.min,
    required this.max,
    required this.step,
    required this.unit,
    required this.value,
  });

  final bool isEnabled;
  final String? automationName;
  final String label;
  final double min;
  final double max;
  final double step;
  final String unit;
  final double? value;

  factory SliderProps.fromJson(Map<String, dynamic> json) => SliderProps(
    isEnabled: _bool(json['isEnabled'], true),
    automationName: _stringOrNull(json['automationName']),
    label: _string(json['label']),
    min: _double(json['min']),
    max: _double(json['max'], 100.0),
    step: _double(json['step'], 1.0),
    unit: _string(json['unit']),
    value: _doubleOrNull(json['value']),
  );
}

final class SliderViewNode extends Node {
  const SliderViewNode({required this.key, required this.value});

  @override
  String get kind => 'sliderView';

  final String key;
  final double? value;

  factory SliderViewNode.fromJson(Map<String, dynamic> json) => SliderViewNode(
    key: _string(json['key']),
    value: _doubleOrNull(json['value']),
  );
}

final class SpacerNode extends Node {
  const SpacerNode({required this.size});

  @override
  String get kind => 'spacer';

  final double size;

  factory SpacerNode.fromJson(Map<String, dynamic> json) =>
      SpacerNode(size: _double(json['size'], 12.0));
}

final class SplitPaneNode extends Node {
  const SplitPaneNode({
    required this.leading,
    required this.trailing,
    required this.leadingExtent,
    required this.gap,
    required this.trailingDrawer,
    required this.collapseBreakpoint,
    required this.trailingFraction,
    this.sidebarCollapsible,
    this.minLeadingExtent,
    this.maxLeadingExtent,
    this.extentStorageKey,
  });

  @override
  String get kind => 'splitPane';

  final Node leading;
  final Node trailing;
  final double leadingExtent;
  final double gap;
  final bool? trailingDrawer;
  final double? collapseBreakpoint;
  final double? trailingFraction;
  final bool? sidebarCollapsible;
  final double? minLeadingExtent;
  final double? maxLeadingExtent;
  final String? extentStorageKey;

  factory SplitPaneNode.fromJson(Map<String, dynamic> json) => SplitPaneNode(
    leading: Node.fromJson(_map(json['leading'])),
    trailing: Node.fromJson(_map(json['trailing'])),
    leadingExtent: _double(json['leadingExtent'], 280.0),
    gap: _double(json['gap'], 16.0),
    trailingDrawer: _boolOrNull(json['trailingDrawer']),
    collapseBreakpoint: _doubleOrNull(json['collapseBreakpoint']),
    trailingFraction: _doubleOrNull(json['trailingFraction']),
    sidebarCollapsible: _boolOrNull(json['sidebarCollapsible']),
    minLeadingExtent: _doubleOrNull(json['minLeadingExtent']),
    maxLeadingExtent: _doubleOrNull(json['maxLeadingExtent']),
    extentStorageKey: _stringOrNull(json['extentStorageKey']),
  );
}

final class StatCardNode extends Node {
  const StatCardNode({
    required this.key,
    required this.label,
    required this.value,
    required this.delta,
    required this.tone,
    required this.icon,
    required this.automationName,
  });

  @override
  String get kind => 'statCard';

  final String key;
  final String label;
  final String value;
  final String? delta;
  final BadgeTone tone;
  final String? icon;
  final String automationName;

  factory StatCardNode.fromJson(Map<String, dynamic> json) => StatCardNode(
    key: _string(json['key']),
    label: _string(json['label']),
    value: _string(json['value']),
    delta: _stringOrNull(json['delta']),
    tone: _enum(BadgeTone.values, json['tone']),
    icon: _stringOrNull(json['icon']),
    automationName: _string(json['automationName']),
  );
}

final class StepperItem {
  const StepperItem({
    required this.id,
    required this.label,
    required this.status,
    required this.description,
  });

  final String id;
  final String label;
  final StepperStatus status;
  final String? description;

  factory StepperItem.fromJson(Map<String, dynamic> json) => StepperItem(
    id: _string(json['id']),
    label: _string(json['label']),
    status: _enum(StepperStatus.values, json['status']),
    description: _stringOrNull(json['description']),
  );
}

final class StepperProps {
  const StepperProps({
    required this.isEnabled,
    required this.automationName,
    required this.steps,
    required this.title,
    required this.activeStepId,
  });

  final bool isEnabled;
  final String? automationName;
  final List<StepperItem> steps;
  final String? title;
  final String? activeStepId;

  factory StepperProps.fromJson(Map<String, dynamic> json) => StepperProps(
    isEnabled: _bool(json['isEnabled'], true),
    automationName: _stringOrNull(json['automationName']),
    steps: [
      for (final item in _list(json['steps'])) StepperItem.fromJson(_map(item)),
    ],
    title: _stringOrNull(json['title']),
    activeStepId: _stringOrNull(json['activeStepId']),
  );
}

final class StepperViewNode extends Node {
  const StepperViewNode({required this.key, required this.activeStepId});

  @override
  String get kind => 'stepperView';

  final String key;
  final String? activeStepId;

  factory StepperViewNode.fromJson(Map<String, dynamic> json) =>
      StepperViewNode(
        key: _string(json['key']),
        activeStepId: _stringOrNull(json['activeStepId']),
      );
}

final class SurfaceNode extends Node {
  const SurfaceNode({
    required this.children,
    required this.surfaceKind,
    required this.title,
    required this.subtitle,
    required this.padding,
    required this.style,
  });

  @override
  String get kind => 'surface';

  final List<Node> children;
  final String surfaceKind;
  final String? title;
  final String? subtitle;
  final double padding;
  final Object? style;

  factory SurfaceNode.fromJson(Map<String, dynamic> json) => SurfaceNode(
    children: [
      for (final item in _list(json['children'])) Node.fromJson(_map(item)),
    ],
    surfaceKind: _string(json['surfaceKind'], 'acrylic'),
    title: _stringOrNull(json['title']),
    subtitle: _stringOrNull(json['subtitle']),
    padding: _double(json['padding'], 18.0),
    style: json['style'],
  );
}

final class TabStripItem {
  const TabStripItem({
    required this.id,
    required this.label,
    required this.icon,
    required this.badge,
  });

  final String id;
  final String label;
  final String? icon;
  final String? badge;

  factory TabStripItem.fromJson(Map<String, dynamic> json) => TabStripItem(
    id: _string(json['id']),
    label: _string(json['label']),
    icon: _stringOrNull(json['icon']),
    badge: _stringOrNull(json['badge']),
  );
}

final class TabStripProps {
  const TabStripProps({
    required this.isEnabled,
    required this.automationName,
    required this.items,
    required this.selectedId,
    required this.onSelect,
  });

  final bool isEnabled;
  final String? automationName;
  final List<TabStripItem> items;
  final String? selectedId;
  final Command? onSelect;

  factory TabStripProps.fromJson(Map<String, dynamic> json) => TabStripProps(
    isEnabled: _bool(json['isEnabled'], true),
    automationName: _stringOrNull(json['automationName']),
    items: [
      for (final item in _list(json['items']))
        TabStripItem.fromJson(_map(item)),
    ],
    selectedId: _stringOrNull(json['selectedId']),
    onSelect: json['onSelect'] is Map
        ? Command.fromJson(_map(json['onSelect']))
        : null,
  );
}

final class TabStripViewNode extends Node {
  const TabStripViewNode({required this.key, required this.selectedId});

  @override
  String get kind => 'tabStripView';

  final String key;
  final String? selectedId;

  factory TabStripViewNode.fromJson(Map<String, dynamic> json) =>
      TabStripViewNode(
        key: _string(json['key']),
        selectedId: _stringOrNull(json['selectedId']),
      );
}

final class TagPillNode extends Node {
  const TagPillNode({
    required this.label,
    required this.tone,
    required this.icon,
  });

  @override
  String get kind => 'tagPill';

  final String label;
  final String tone;
  final String? icon;

  factory TagPillNode.fromJson(Map<String, dynamic> json) => TagPillNode(
    label: _string(json['label']),
    tone: _string(json['tone'], 'neutral'),
    icon: _stringOrNull(json['icon']),
  );
}

final class TextNode extends Node {
  const TextNode({
    required this.value,
    required this.tone,
    required this.tabular,
    required this.mono,
    required this.size,
  });

  @override
  String get kind => 'text';

  final String value;
  final String tone;
  final bool tabular;
  final bool mono;
  final double? size;

  factory TextNode.fromJson(Map<String, dynamic> json) => TextNode(
    value: _string(json['value']),
    tone: _string(json['tone']),
    tabular: _bool(json['tabular']),
    mono: _bool(json['mono']),
    size: _doubleOrNull(json['size']),
  );
}

final class ThreadRowNode extends Node {
  const ThreadRowNode({
    required this.key,
    required this.title,
    required this.icon,
    required this.command,
    required this.preview,
    required this.active,
    required this.unread,
    required this.working,
    required this.pinned,
    required this.automationName,
  });

  @override
  String get kind => 'threadRow';

  final String key;
  final String title;
  final String icon;
  final Command? command;
  final String? preview;
  final bool active;
  final int unread;
  final bool working;
  final bool pinned;
  final String automationName;

  factory ThreadRowNode.fromJson(Map<String, dynamic> json) => ThreadRowNode(
    key: _string(json['key']),
    title: _string(json['title']),
    icon: _string(json['icon']),
    command: json['command'] is Map
        ? Command.fromJson(_map(json['command']))
        : null,
    preview: _stringOrNull(json['preview']),
    active: _bool(json['active']),
    unread: _int(json['unread']),
    working: _bool(json['working']),
    pinned: _bool(json['pinned']),
    automationName: _string(json['automationName']),
  );
}

final class ToastNode extends Node {
  const ToastNode({required this.message});

  @override
  String get kind => 'toast';

  final String message;

  factory ToastNode.fromJson(Map<String, dynamic> json) =>
      ToastNode(message: _string(json['message']));
}

final class ToggleSwitchProps {
  const ToggleSwitchProps({
    required this.isEnabled,
    required this.automationName,
    required this.label,
    required this.onContent,
    required this.offContent,
    required this.isOn,
    required this.onChange,
    required this.locked,
    required this.lockedReason,
  });

  final bool isEnabled;
  final String? automationName;
  final String label;
  final String? onContent;
  final String? offContent;
  final bool? isOn;
  final Command? onChange;
  final bool locked;
  final String? lockedReason;

  factory ToggleSwitchProps.fromJson(Map<String, dynamic> json) =>
      ToggleSwitchProps(
        isEnabled: _bool(json['isEnabled'], true),
        automationName: _stringOrNull(json['automationName']),
        label: _string(json['label']),
        onContent: _stringOrNull(json['onContent']),
        offContent: _stringOrNull(json['offContent']),
        isOn: _boolOrNull(json['isOn']),
        onChange: json['onChange'] is Map
            ? Command.fromJson(_map(json['onChange']))
            : null,
        locked: _bool(json['locked']),
        lockedReason: _stringOrNull(json['lockedReason']),
      );
}

final class ToggleSwitchViewNode extends Node {
  const ToggleSwitchViewNode({required this.key, required this.isOn});

  @override
  String get kind => 'toggleSwitchView';

  final String key;
  final bool isOn;

  factory ToggleSwitchViewNode.fromJson(Map<String, dynamic> json) =>
      ToggleSwitchViewNode(
        key: _string(json['key']),
        isOn: _bool(json['isOn']),
      );
}

final class TreeItem {
  const TreeItem({
    required this.id,
    required this.label,
    required this.parentId,
    required this.icon,
    required this.isFolder,
  });

  final String id;
  final String label;
  final String? parentId;
  final String? icon;
  final bool isFolder;

  factory TreeItem.fromJson(Map<String, dynamic> json) => TreeItem(
    id: _string(json['id']),
    label: _string(json['label']),
    parentId: _stringOrNull(json['parentId']),
    icon: _stringOrNull(json['icon']),
    isFolder: _bool(json['isFolder']),
  );
}

final class TreeProps {
  const TreeProps({
    required this.isEnabled,
    required this.automationName,
    required this.nodes,
    required this.selectedId,
    required this.expandedIds,
  });

  final bool isEnabled;
  final String? automationName;
  final List<TreeItem> nodes;
  final String? selectedId;
  final List<String>? expandedIds;

  factory TreeProps.fromJson(Map<String, dynamic> json) => TreeProps(
    isEnabled: _bool(json['isEnabled'], true),
    automationName: _stringOrNull(json['automationName']),
    nodes: [
      for (final item in _list(json['nodes'])) TreeItem.fromJson(_map(item)),
    ],
    selectedId: _stringOrNull(json['selectedId']),
    expandedIds: json['expandedIds'] == null
        ? null
        : [for (final item in _list(json['expandedIds'])) _string(item)],
  );
}

final class TreeViewNode extends Node {
  const TreeViewNode({
    required this.key,
    required this.selectedId,
    required this.expandedIds,
  });

  @override
  String get kind => 'treeView';

  final String key;
  final String? selectedId;
  final List<String> expandedIds;

  factory TreeViewNode.fromJson(Map<String, dynamic> json) => TreeViewNode(
    key: _string(json['key']),
    selectedId: _stringOrNull(json['selectedId']),
    expandedIds: [for (final item in _list(json['expandedIds'])) _string(item)],
  );
}

final class WebBrowserNode extends Node {
  const WebBrowserNode({
    required this.key,
    required this.url,
    required this.title,
    required this.height,
    required this.executionMode,
    required this.chrome,
    required this.embedBlocked,
    required this.automationName,
  });

  @override
  String get kind => 'webBrowser';

  final String key;
  final String url;
  final String? title;
  final double height;
  final String executionMode;
  final String chrome;
  final bool embedBlocked;
  final String automationName;

  factory WebBrowserNode.fromJson(Map<String, dynamic> json) => WebBrowserNode(
    key: _string(json['key']),
    url: _string(json['url']),
    title: _stringOrNull(json['title']),
    height: _double(json['height'], 520.0),
    executionMode: _string(json['executionMode'], 'wasm-ui'),
    chrome: _string(json['chrome'], 'full'),
    embedBlocked: _bool(json['embedBlocked']),
    automationName: _string(json['automationName']),
  );
}

final class WorkbenchPageNode extends Node {
  const WorkbenchPageNode({
    required this.key,
    required this.title,
    required this.stage,
    required this.subtitle,
    required this.headerActions,
    required this.toolbar,
    required this.banner,
    required this.padStage,
    required this.automationName,
  });

  @override
  String get kind => 'workbenchPage';

  final String key;
  final String title;
  final Node stage;
  final String? subtitle;
  final Node? headerActions;
  final Node? toolbar;
  final Node? banner;
  final bool padStage;
  final String automationName;

  factory WorkbenchPageNode.fromJson(Map<String, dynamic> json) =>
      WorkbenchPageNode(
        key: _string(json['key']),
        title: _string(json['title']),
        stage: Node.fromJson(_map(json['stage'])),
        subtitle: _stringOrNull(json['subtitle']),
        headerActions: json['headerActions'] is Map
            ? Node.fromJson(_map(json['headerActions']))
            : null,
        toolbar: json['toolbar'] is Map
            ? Node.fromJson(_map(json['toolbar']))
            : null,
        banner: json['banner'] is Map
            ? Node.fromJson(_map(json['banner']))
            : null,
        padStage: _bool(json['padStage'], true),
        automationName: _string(json['automationName']),
      );
}

/// The chart kinds a live chart draws (`ChartRefusals.Kinds`).
const liveChartKinds = {'bar', 'line', 'area', 'pie'};

final class ToggleNode extends Node {
  const ToggleNode({
    required this.key,
    required this.label,
    required this.isOn,
    required this.onToggle,
    this.isEnabled = true,
  });

  final String key;
  final String label;
  final bool isOn;
  final Command onToggle;
  final bool isEnabled;

  @override
  String get kind => 'toggle';

  factory ToggleNode.fromJson(Map<String, dynamic> json) => ToggleNode(
    key: _string(json['key']),
    label: _string(json['label']),
    isOn: _bool(json['isOn']),
    onToggle: Command.fromJson(_map(json['onToggle'])),
    isEnabled: _bool(json['isEnabled'], true),
  );
}

final class CheckBoxNode extends Node {
  const CheckBoxNode({
    required this.key,
    required this.label,
    required this.isOn,
    required this.onToggle,
    this.isEnabled = true,
  });

  final String key;
  final String label;
  final bool isOn;
  final Command onToggle;
  final bool isEnabled;

  @override
  String get kind => 'checkBox';

  factory CheckBoxNode.fromJson(Map<String, dynamic> json) => CheckBoxNode(
    key: _string(json['key']),
    label: _string(json['label']),
    isOn: _bool(json['isOn']),
    onToggle: Command.fromJson(_map(json['onToggle'])),
    isEnabled: _bool(json['isEnabled'], true),
  );
}

final class SliderNode extends Node {
  const SliderNode({
    required this.key,
    required this.label,
    required this.value,
    required this.min,
    required this.max,
    required this.onChange,
    this.step = 1,
    this.isEnabled = true,
  });

  final String key;
  final String label;
  final double value;
  final double min;
  final double max;
  final Command onChange;
  final double step;
  final bool isEnabled;

  @override
  String get kind => 'slider';

  factory SliderNode.fromJson(Map<String, dynamic> json) => SliderNode(
    key: _string(json['key']),
    label: _string(json['label']),
    value: _double(json['value']),
    min: _double(json['min']),
    max: _double(json['max'], 100),
    onChange: Command.fromJson(_map(json['onChange'])),
    step: _double(json['step'], 1),
    isEnabled: _bool(json['isEnabled'], true),
  );
}

final class SelectNode extends Node {
  const SelectNode({
    required this.key,
    required this.label,
    required this.selectedId,
    required this.options,
    required this.onSelect,
    this.isEnabled = true,
  });

  final String key;
  final String label;
  final String? selectedId;
  final List<ComboBoxOption> options;
  final Command onSelect;
  final bool isEnabled;

  @override
  String get kind => 'select';

  factory SelectNode.fromJson(Map<String, dynamic> json) => SelectNode(
    key: _string(json['key']),
    label: _string(json['label']),
    selectedId: _stringOrNull(json['selectedId']),
    options: [
      for (final item in _list(json['options']))
        ComboBoxOption.fromJson(_map(item)),
    ],
    onSelect: Command.fromJson(_map(json['onSelect'])),
    isEnabled: _bool(json['isEnabled'], true),
  );
}

final class TabsNode extends Node {
  const TabsNode({
    required this.key,
    required this.selectedId,
    required this.items,
    required this.onSelect,
  });

  final String key;
  final String? selectedId;
  final List<TabStripItem> items;
  final Command onSelect;

  @override
  String get kind => 'tabs';

  factory TabsNode.fromJson(Map<String, dynamic> json) => TabsNode(
    key: _string(json['key']),
    selectedId: _stringOrNull(json['selectedId']),
    items: [
      for (final item in _list(json['items']))
        TabStripItem.fromJson(_map(item)),
    ],
    onSelect: Command.fromJson(_map(json['onSelect'])),
  );
}

final class KanbanBoardNode extends Node {
  const KanbanBoardNode({
    required this.key,
    required this.columns,
    required this.cards,
    required this.onMoveCard,
    this.selectedCardId,
  });

  final String key;
  final List<KanbanColumnItem> columns;
  final List<KanbanCardItem> cards;
  final Command onMoveCard;
  final String? selectedCardId;

  @override
  String get kind => 'kanbanBoard';

  factory KanbanBoardNode.fromJson(Map<String, dynamic> json) =>
      KanbanBoardNode(
        key: _string(json['key']),
        columns: [
          for (final item in _list(json['columns']))
            KanbanColumnItem.fromJson(_map(item)),
        ],
        cards: [
          for (final item in _list(json['cards']))
            KanbanCardItem.fromJson(_map(item)),
        ],
        onMoveCard: Command.fromJson(_map(json['onMoveCard'])),
        selectedCardId: _stringOrNull(json['selectedCardId']),
      );
}

final class CodeDiffNode extends Node {
  const CodeDiffNode({
    required this.key,
    required this.files,
    required this.verdict,
    required this.comments,
    this.onComment,
  });

  final String key;
  final List<DiffFileEntry> files;
  final DiffVerdict verdict;
  final List<DiffCommentEntry> comments;
  final Command? onComment;

  @override
  String get kind => 'codeDiff';

  factory CodeDiffNode.fromJson(Map<String, dynamic> json) => CodeDiffNode(
    key: _string(json['key']),
    files: [
      for (final item in _list(json['files']))
        DiffFileEntry.fromJson(_map(item)),
    ],
    verdict: _enum(DiffVerdict.values, json['verdict']),
    comments: [
      for (final item in _list(json['comments']))
        DiffCommentEntry.fromJson(_map(item)),
    ],
    onComment: json['onComment'] is Map
        ? Command.fromJson(_map(json['onComment']))
        : null,
  );
}

final class DiagramCanvasNode extends Node {
  const DiagramCanvasNode({
    required this.key,
    required this.revision,
    required this.elements,
    required this.edges,
    this.selectedElementId,
    this.onMutate,
  });

  final String key;
  final int revision;
  final List<CanvasElement> elements;
  final List<CanvasEdge> edges;
  final String? selectedElementId;
  final Command? onMutate;

  @override
  String get kind => 'diagramCanvas';

  factory DiagramCanvasNode.fromJson(Map<String, dynamic> json) =>
      DiagramCanvasNode(
        key: _string(json['key']),
        revision: _int(json['revision']),
        elements: [
          for (final item in _list(json['elements']))
            CanvasElement.fromJson(_map(item)),
        ],
        edges: [
          for (final item in _list(json['edges']))
            CanvasEdge.fromJson(_map(item)),
        ],
        selectedElementId: _stringOrNull(json['selectedElementId']),
        onMutate: json['onMutate'] is Map
            ? Command.fromJson(_map(json['onMutate']))
            : null,
      );
}

final class PagedTableNode extends Node {
  const PagedTableNode({
    required this.key,
    required this.columns,
    required this.rows,
    required this.page,
    required this.total,
    required this.onQuery,
    this.selectedRowId,
    this.error,
  });

  final String key;
  final List<QueryTableColumn> columns;
  final List<List<String>> rows;
  final int page;
  final int total;
  final Command onQuery;
  final String? selectedRowId;
  final String? error;

  @override
  String get kind => 'pagedTable';

  factory PagedTableNode.fromJson(Map<String, dynamic> json) => PagedTableNode(
    key: _string(json['key']),
    columns: [
      for (final item in _list(json['columns']))
        QueryTableColumn.fromJson(_map(item)),
    ],
    rows: [
      for (final row in _list(json['rows']))
        [for (final cell in _list(row)) _string(cell)],
    ],
    page: _int(json['page'], 1),
    total: _int(json['total']),
    onQuery: Command.fromJson(_map(json['onQuery'])),
    selectedRowId: _stringOrNull(json['selectedRowId']),
    error: _stringOrNull(json['error']),
  );
}
