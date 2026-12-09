import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

/// The brain map: the person's brain at the core and every app around it.
///
/// The map is an Explore surface, not the home. It stays available to the graph
/// view and to tests while the home answers "what needs me now?".
({List<BrainNode3D> nodes, List<BrainSynapse3D> synapses}) desktopBrainTopology(
  List<SmartAppTileSpec> apps, {
  Set<String> open = const {},
  Set<String> working = const {},
}) => liveBrainTopology(
  core: const BrainNode3D(
    id: 'brain',
    label: 'Your Brain',
    uri: 'neuron://local/brain',
    kind: BrainNodeKind.assistant,
    position: (0.0, 0.0, 0.0),
    status: BrainNodeStatus.active,
    subtitle: 'Kernel',
    appId: 'ino',
  ),
  members: [
    for (final app in apps)
      BrainNode3D(
        id: app.id,
        label: app.name,
        uri: app.neuronUri,
        kind: _brainKindFor(app.category),
        position: (0.0, 0.0, 0.0),
        subtitle: app.category,
        appId: app.id,
      ),
  ],
  active: open,
  working: working,
);

BrainNodeKind _brainKindFor(String category) =>
    switch (category.toLowerCase()) {
      'intelligence' || 'social' => BrainNodeKind.assistant,
      'workspace' => BrainNodeKind.storage,
      'developer' => BrainNodeKind.compute,
      'system' => BrainNodeKind.workflow,
      _ => BrainNodeKind.app,
    };
