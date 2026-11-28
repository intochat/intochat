import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

/// One app's small living brain (`app:{appId}`): the app's screen neuron at
/// the core with its view and every open tab around it; the selected tab
/// carries a live pulse.
({List<BrainNode3D> nodes, List<BrainSynapse3D> synapses}) appBrainTopology({
  required String appId,
  required String title,
  required String neuronUri,
  List<({String key, String label, bool selected})> tabs = const [],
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
    },
  );
}

/// The window chrome's Live Brain popover body: a compact [BrainScene3D] of
/// one app's brain.
class AppBrainPopover extends StatelessWidget {
  const AppBrainPopover({
    super.key,
    required this.appId,
    required this.title,
    required this.neuronUri,
    this.tabs = const [],
  });

  final String appId;
  final String title;
  final String neuronUri;
  final List<({String key, String label, bool selected})> tabs;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final brain = appBrainTopology(
      appId: appId,
      title: title,
      neuronUri: neuronUri,
      tabs: tabs,
    );
    return SizedBox(
      key: ValueKey('app-brain-popover-$appId'),
      width: 340,
      height: 300,
      child: Padding(
        padding: const EdgeInsets.all(12),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(
              '$title · live brain',
              style: UiType.textStyle(
                13,
                weight: FontWeight.w600,
                color: c.textStrong,
              ),
            ),
            const SizedBox(height: 2),
            Text(
              '${brain.nodes.length} neurons · $neuronUri',
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(11, color: c.textMuted),
            ),
            const SizedBox(height: 8),
            Expanded(
              child: BrainScene3D(
                nodes: brain.nodes,
                synapses: brain.synapses,
                selectedId: 'app:$appId',
                compact: true,
                showHud: false,
              ),
            ),
          ],
        ),
      ),
    );
  }
}
