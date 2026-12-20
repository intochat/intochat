part of 'app_brain_popover.dart';


String appMemoryScope(String appId) => 'memory/apps/$appId';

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

typedef AppBrainInvariant = ({String rule, bool holds});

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

