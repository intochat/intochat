import 'package:flutter/foundation.dart';

import 'stage_models.dart';

/// Local stage state for the first slice. The real stage will be backed by the
/// kernel's stage host; this controller keeps the same intents and projection
/// shape so the UI does not change when the transport arrives.
final class StageController extends ChangeNotifier {
  StageController()
    : stage = const Stage(
        id: 'cloud-architecture',
        title: 'Cloud architecture review',
        subtitle: 'Space · Cloud · live',
        participants: [me, maya, ino],
      );

  static const me = StageActor(
    id: 'you',
    name: 'You',
    kind: StageActorKind.person,
    initials: 'VH',
  );
  static const maya = StageActor(
    id: 'maya',
    name: 'Maya',
    kind: StageActorKind.person,
    initials: 'MK',
  );
  static const ino = StageActor(
    id: 'ino',
    name: 'Ino',
    kind: StageActorKind.agent,
    initials: 'IN',
  );

  final Stage stage;
  final List<StageMessage> messages = [
    const StageMessage(
      id: 'm1',
      author: maya,
      kind: StageMessageKind.person,
      text: 'Let’s sketch the deploy path before I touch the gateway.',
    ),
    const StageMessage(
      id: 'm2',
      author: ino,
      kind: StageMessageKind.ino,
      text:
          'I put the gateway, the Ino agent, Files VFS and ArtCraft on the canvas. '
          'The queue is the open question — want it between the agent and Files?',
    ),
    const StageMessage(
      id: 'm3',
      author: maya,
      kind: StageMessageKind.person,
      text: 'Yes. Add the queue and label the retry edge.',
    ),
    const StageMessage(
      id: 'm4',
      author: ino,
      kind: StageMessageKind.system,
      text: 'Ino proposed 2 changes',
    ),
  ];

  final List<CanvasNode> nodes = [
    const CanvasNode(
      id: 'gateway',
      label: 'Gateway',
      detail: 'edge · public',
      x: .20,
      y: .27,
      tone: CanvasTone.accent,
    ),
    const CanvasNode(
      id: 'agent',
      label: 'Ino agent',
      detail: 'reason · act',
      x: .50,
      y: .27,
      tone: CanvasTone.done,
    ),
    const CanvasNode(
      id: 'files',
      label: 'Files VFS',
      detail: '/work/*',
      x: .80,
      y: .27,
      tone: CanvasTone.working,
    ),
    const CanvasNode(
      id: 'markdraw',
      label: 'Markdraw',
      detail: 'canvas · vfs',
      x: .34,
      y: .68,
    ),
    const CanvasNode(
      id: 'artcraft',
      label: 'ArtCraft',
      detail: 'live app',
      x: .66,
      y: .68,
      tone: CanvasTone.accent,
    ),
  ];

  final List<CanvasEdge> edges = [
    const CanvasEdge(from: 'gateway', to: 'agent'),
    const CanvasEdge(from: 'agent', to: 'files', label: 'read · write'),
    const CanvasEdge(from: 'agent', to: 'markdraw'),
    const CanvasEdge(from: 'files', to: 'artcraft'),
  ];

  List<CanvasNode> ghostNodes = const [
    CanvasNode(
      id: 'queue',
      label: 'Queue',
      detail: 'durable · retry',
      x: .50,
      y: .47,
      tone: CanvasTone.accent,
      ghost: true,
    ),
  ];
  List<CanvasEdge> ghostEdges = const [
    CanvasEdge(from: 'agent', to: 'queue', ghost: true),
    CanvasEdge(from: 'queue', to: 'files', label: 'retry', ghost: true),
  ];
  bool proposalOpen = true;
  String? selectedNodeId;
  bool inoDrawing = false;
  bool _disposed = false;

  @override
  void dispose() {
    _disposed = true;
    super.dispose();
  }

  void selectNode(String? id) {
    if (selectedNodeId == id) return;
    selectedNodeId = id;
    notifyListeners();
  }

  void moveNode(String id, double dx, double dy) {
    final index = nodes.indexWhere((node) => node.id == id);
    if (index < 0) return;
    final node = nodes[index];
    nodes[index] = node.copyWith(
      x: (node.x + dx).clamp(.08, .92),
      y: (node.y + dy).clamp(.10, .90),
    );
    notifyListeners();
  }

  void proposeQueue() {
    if (proposalOpen) return;
    ghostNodes = const [
      CanvasNode(
        id: 'queue',
        label: 'Queue',
        detail: 'durable · retry',
        x: .50,
        y: .47,
        tone: CanvasTone.accent,
        ghost: true,
      ),
    ];
    ghostEdges = const [
      CanvasEdge(from: 'agent', to: 'queue', ghost: true),
      CanvasEdge(from: 'queue', to: 'files', label: 'retry', ghost: true),
    ];
    proposalOpen = true;
    inoDrawing = false;
    notifyListeners();
  }

  void applyProposal() {
    if (!proposalOpen) return;
    nodes.addAll(ghostNodes.map((node) => node.copyWith(ghost: false)));
    edges.addAll(
      ghostEdges.map(
        (edge) => CanvasEdge(from: edge.from, to: edge.to, label: edge.label),
      ),
    );
    ghostNodes = const [];
    ghostEdges = const [];
    proposalOpen = false;
    selectedNodeId = 'queue';
    messages.add(
      const StageMessage(
        id: 'm5',
        author: ino,
        kind: StageMessageKind.system,
        text: 'Ino added Queue and the retry edge',
      ),
    );
    notifyListeners();
  }

  void rejectProposal() {
    if (!proposalOpen) return;
    ghostNodes = const [];
    ghostEdges = const [];
    proposalOpen = false;
    messages.add(
      const StageMessage(
        id: 'm6',
        author: ino,
        kind: StageMessageKind.system,
        text: 'Ino kept the canvas unchanged',
      ),
    );
    notifyListeners();
  }

  void askInoToDraw() {
    inoDrawing = true;
    notifyListeners();
    // The first slice has no transport; a real run streams the ops back.
    Future<void>.delayed(const Duration(milliseconds: 700), () {
      if (_disposed) return;
      inoDrawing = false;
      proposeQueue();
    });
  }

  void addNode() {
    final n = nodes.length;
    final node = CanvasNode(
      id: 'service-$n',
      label: 'Service ${n + 1}',
      detail: 'new surface',
      x: (.25 + (n % 3) * .22).clamp(.12, .88),
      y: (.48 + (n % 2) * .18).clamp(.15, .85),
    );
    nodes.add(node);
    selectedNodeId = node.id;
    notifyListeners();
  }

  void send(String raw) {
    final text = raw.trim();
    if (text.isEmpty) return;
    messages.add(
      StageMessage(
        id: 'm${messages.length + 1}',
        author: me,
        kind: StageMessageKind.person,
        text: text,
      ),
    );
    final lower = text.toLowerCase();
    if (lower.contains('queue') ||
        lower.contains('draw') ||
        lower.contains('deploy')) {
      proposeQueue();
      messages.add(
        StageMessage(
          id: 'm${messages.length + 1}',
          author: ino,
          kind: StageMessageKind.system,
          text: 'Ino proposed the queue on the canvas',
        ),
      );
    } else {
      messages.add(
        StageMessage(
          id: 'm${messages.length + 1}',
          author: ino,
          kind: StageMessageKind.ino,
          text:
              'I can sketch that. Say “draw it” and I’ll put it on the canvas, '
              'or open Files and I’ll read the tree first.',
        ),
      );
    }
    notifyListeners();
  }
}
