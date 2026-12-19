import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

/// The memory scope one app records and recalls for itself (`MemoryScopes.App`
/// on the server: `memory/apps/{appId}`).
String appMemoryScope(String appId) => 'memory/apps/$appId';

/// One app's small living brain (`app:{appId}`): the app's screen neuron at
/// the core with its view, every open tab, each UI child neuron mounted right
/// now ([children], key paths) and the app's own memory scope around it; the
/// selected tab carries a live pulse.
({List<BrainNode3D> nodes, List<BrainSynapse3D> synapses}) appBrainTopology({
  required String appId,
  required String title,
  required String neuronUri,
  List<({String key, String label, bool selected})> tabs = const [],
  List<String> children = const [],
}) {
  final members = <BrainNode3D>[
    BrainNode3D(
      id: 'app:$appId/view',
      label: '$title view',
      uri: '$neuronUri/view',
      kind: BrainNodeKind.app,
      position: (0.0, 0.0, 0.0),
      subtitle: 'Screen view',
    ),
    for (final tab in tabs)
      BrainNode3D(
        id: 'app:$appId/tab/${tab.key}',
        label: tab.label,
        uri: '$neuronUri/${tab.key}',
        kind: BrainNodeKind.workflow,
        position: (0.0, 0.0, 0.0),
        subtitle: tab.selected ? 'Open tab' : 'Tab',
      ),
    for (final path in children)
      BrainNode3D(
        id: 'app:$appId/child/$path',
        label: path.split('/').last,
        uri: '$neuronUri/children/$path',
        kind: BrainNodeKind.compute,
        position: (0.0, 0.0, 0.0),
        subtitle: 'UI child neuron',
      ),
    BrainNode3D(
      id: 'app:$appId/memory',
      label: 'App memory',
      uri: appMemoryScope(appId),
      kind: BrainNodeKind.storage,
      position: (0.0, 0.0, 0.0),
      subtitle: appMemoryScope(appId),
    ),
  ];
  return liveBrainTopology(
    core: BrainNode3D(
      id: 'app:$appId',
      label: title,
      uri: neuronUri,
      kind: BrainNodeKind.assistant,
      position: (0.0, 0.0, 0.0),
      status: BrainNodeStatus.active,
      subtitle: 'Screen neuron',
      appId: appId,
    ),
    members: members,
    active: {
      'app:$appId/view',
      for (final tab in tabs)
        if (tab.selected) 'app:$appId/tab/${tab.key}',
      for (final path in children) 'app:$appId/child/$path',
    },
  );
}

/// One rule an app brain keeps, and whether this brain keeps it now.
typedef AppBrainInvariant = ({String rule, bool holds});

/// The rules every app brain keeps: one core, every neuron scoped to the app
/// and wired to the core, no two neurons drawn on the same point, and memory
/// held in the app's own scope only.
List<AppBrainInvariant> appBrainInvariants(
  String appId,
  ({List<BrainNode3D> nodes, List<BrainSynapse3D> synapses}) brain,
) {
  final core = 'app:$appId';
  final ids = brain.nodes.map((n) => n.id).toList();
  final members = ids.where((id) => id != core).toSet();
  final wired = brain.synapses
      .where((s) => s.fromId == core)
      .map((s) => s.toId)
      .toSet();
  var closest = double.infinity;
  final points = brain.nodes.map((n) => n.position).toList();
  for (var i = 0; i < points.length; i++) {
    for (var j = i + 1; j < points.length; j++) {
      final (ax, ay, az) = points[i];
      final (bx, by, bz) = points[j];
      closest = math.min(
        closest,
        math.sqrt(
          (ax - bx) * (ax - bx) + (ay - by) * (ay - by) + (az - bz) * (az - bz),
        ),
      );
    }
  }
  final memory = brain.nodes.where((n) => n.kind == BrainNodeKind.storage);
  return [
    (
      rule: 'One screen neuron at the core',
      holds: ids.where((id) => id == core).length == 1,
    ),
    (
      rule: 'Every neuron belongs to $appId',
      holds: ids.every((id) => id.startsWith(core)),
    ),
    (
      rule: 'Every neuron is wired to the core',
      holds: wired.containsAll(members),
    ),
    (rule: 'No two neurons share a point', holds: closest > 0.05),
    (
      rule: 'Memory stays in ${appMemoryScope(appId)}',
      holds:
          memory.isNotEmpty &&
          memory.every((n) => n.uri == appMemoryScope(appId)),
    ),
  ];
}

/// The window chrome's Live Brain popover body: a compact [WholeBrainScene] of
/// one app's brain, and its State & Invariants.
class AppBrainPopover extends StatefulWidget {
  const AppBrainPopover({
    super.key,
    required this.appId,
    required this.title,
    required this.neuronUri,
    this.tabs = const [],
    this.children,
    this.dataSource,
  });

  final String appId;
  final String title;
  final String neuronUri;
  final List<({String key, String label, bool selected})> tabs;

  /// The app's mounted UI child neurons; null reads them live from
  /// [LiveChildNeurons].
  final List<String>? children;

  /// Optional live telemetry stream; falls back to the scoped app topology.
  final BrainTelemetryDataSource? dataSource;

  @override
  State<AppBrainPopover> createState() => _AppBrainPopoverState();
}

class _AppBrainPopoverState extends State<AppBrainPopover> {
  bool _invariants = false;

  @override
  Widget build(BuildContext context) {
    final fixed = widget.children;
    if (fixed != null) return _body(context, fixed);
    return ListenableBuilder(
      listenable: LiveChildNeurons.instance,
      builder: (context, _) =>
          _body(context, LiveChildNeurons.instance.childrenOf(widget.appId)),
    );
  }

  Widget _body(BuildContext context, List<String> children) {
    final c = UiColors.of(context);
    final appId = widget.appId;
    final brain = appBrainTopology(
      appId: appId,
      title: widget.title,
      neuronUri: widget.neuronUri,
      tabs: widget.tabs,
      children: children,
    );
    return SizedBox(
      key: ValueKey('app-brain-popover-$appId'),
      width: 372,
      height: 320,
      child: Padding(
        padding: const EdgeInsets.all(12),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              children: [
                Expanded(
                  child: Text(
                    '${widget.title} · live brain',
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      13,
                      weight: FontWeight.w600,
                      color: c.textStrong,
                    ),
                  ),
                ),
                _tab(context, 'Brain', !_invariants, () {
                  setState(() => _invariants = false);
                }, 'app-brain-tab-brain'),
                const SizedBox(width: 4),
                _tab(context, 'State & Invariants', _invariants, () {
                  setState(() => _invariants = true);
                }, 'app-brain-tab-invariants'),
                const SizedBox(width: 6),
                Tooltip(
                  message: 'Open Full 3D Whole-Brain Observatory (Micro / GI)',
                  child: InkWell(
                    key: const ValueKey('app-brain-open-observatory'),
                    borderRadius: BorderRadius.circular(6),
                    onTap: () => _openFullObservatory(context, brain),
                    child: Padding(
                      padding: const EdgeInsets.all(4),
                      child: Icon(
                        LucideIcons.maximize2,
                        size: 13.5,
                        color: c.accent,
                      ),
                    ),
                  ),
                ),
              ],
            ),
            const SizedBox(height: 2),
            Text(
              '${brain.nodes.length} neurons · ${brain.synapses.length} synapses · ${children.length} UI children',
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(12, color: c.textMuted),
            ),
            const SizedBox(height: 8),
            Expanded(
              child: _invariants
                  ? _invariantList(context, brain)
                  : WholeBrainScene(
                      key: ValueKey('app-brain-scene-$appId'),
                      dataSource: widget.dataSource,
                      initialSnapshot: BrainVizSnapshot.fromLegacyTopology(
                        nodes: brain.nodes,
                        synapses: brain.synapses,
                      ),
                      selectedElementId: 'app:$appId',
                      compact: true,
                      showTimeline: false,
                      showHud: false,
                      showInspector: false,
                    ),
            ),
          ],
        ),
      ),
    );
  }

  void _openFullObservatory(
    BuildContext context,
    ({List<BrainNode3D> nodes, List<BrainSynapse3D> synapses}) fallbackBrain,
  ) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final dataSource = widget.dataSource;
    final navigator = Navigator.of(context, rootNavigator: true);
    navigator.pop();

    showGeneralDialog<void>(
      context: navigator.context,
      barrierDismissible: true,
      barrierLabel: 'Close 3D Whole-Brain Observatory',
      barrierColor: c.scrim,
      pageBuilder: (dialogCtx, _, _) {
        return SafeArea(
          child: Padding(
            padding: const EdgeInsets.all(20),
            child: Material(
              color: UiColors.transparent,
              child: ClipRRect(
                borderRadius: BorderRadius.circular(tokens.panel),
                child: Container(
                  key: const ValueKey('whole-brain-observatory-modal'),
                  decoration: BoxDecoration(
                    color: c.surfacePage,
                    borderRadius: BorderRadius.circular(tokens.panel),
                    border: Border.all(color: c.borderStrong),
                    boxShadow: UiShadows.xl(c),
                  ),
                  child: Stack(
                    fit: StackFit.expand,
                    children: [
                      WholeBrainScene(
                        dataSource: dataSource,
                        initialSnapshot: dataSource == null
                            ? BrainVizSnapshot.fromLegacyTopology(
                                nodes: fallbackBrain.nodes,
                                synapses: fallbackBrain.synapses,
                              )
                            : null,
                        initialZoom: 2.60,
                        compact: false,
                        showHud: true,
                        showTimeline: true,
                        showInspector: true,
                      ),
                      Positioned(
                        top: 12,
                        right: 14,
                        child: UiMixButton.preset(
                          key: const ValueKey('whole-brain-observatory-close'),
                          label: 'Close Observatory',
                          style: UiMixButtonStyle.secondary,
                          iconData: LucideIcons.minimize2,
                          compact: true,
                          onPressed: () => Navigator.of(dialogCtx).pop(),
                        ),
                      ),
                    ],
                  ),
                ),
              ),
            ),
          ),
        );
      },
    );
  }

  Widget _tab(
    BuildContext context,
    String label,
    bool selected,
    VoidCallback onTap,
    String key,
  ) {
    final c = UiColors.of(context);
    return InkWell(
      key: ValueKey(key),
      borderRadius: BorderRadius.circular(6),
      onTap: onTap,
      child: Padding(
        padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 2),
        child: Text(
          label,
          style: UiType.textStyle(
            12,
            weight: selected ? FontWeight.w600 : FontWeight.w400,
            color: selected ? c.textStrong : c.textMuted,
          ),
        ),
      ),
    );
  }

  Widget _invariantList(
    BuildContext context,
    ({List<BrainNode3D> nodes, List<BrainSynapse3D> synapses}) brain,
  ) {
    final c = UiColors.of(context);
    final rules = appBrainInvariants(widget.appId, brain);
    return ListView(
      key: ValueKey('app-brain-invariants-${widget.appId}'),
      children: [
        _line(context, 'Neuron', widget.neuronUri),
        _line(context, 'Memory scope', appMemoryScope(widget.appId)),
        const SizedBox(height: 6),
        for (final rule in rules)
          Padding(
            padding: const EdgeInsets.symmetric(vertical: 2),
            child: Row(
              children: [
                Icon(
                  rule.holds ? Icons.check_circle_outline : Icons.error_outline,
                  size: 14,
                  color: rule.holds ? c.textStrong : c.textMuted,
                ),
                const SizedBox(width: 6),
                Expanded(
                  child: Text(
                    rule.rule,
                    style: UiType.textStyle(12, color: c.textStrong),
                  ),
                ),
              ],
            ),
          ),
      ],
    );
  }

  Widget _line(BuildContext context, String label, String value) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 1),
      child: Text(
        '$label: $value',
        maxLines: 1,
        overflow: TextOverflow.ellipsis,
        style: UiType.textStyle(12, color: c.textMuted),
      ),
    );
  }
}
