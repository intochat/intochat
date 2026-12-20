import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../features/browser/ui_web_browser.dart';
import '../components/workspace/ui_workspace_components.dart';
import '../core/friendly_error_formatter.dart';
import '../core/neuron_method_caller.dart';
import '../focus_registry.dart';
import '../nodes/core/neuron_ref.dart';
import '../nodes/core/node_renderer.dart';
import '../nodes/data/brain_scene.dart';
import '../nodes/feedback/empty_and_error_nodes.dart';
import '../nodes/node_context.dart';
import '../primitives/feedback/error_boundary_card.dart';
import '../runtime/models/models.dart';
import 'brain_session_controller.dart';
import 'child_route.dart';
import 'live_child_neurons.dart';
import 'shell_activation.dart';

part 'view_host_lifecycle.dart';
part 'view_host_render.dart';
part 'view_host_states.dart';

@immutable
final class ViewHostOverrides {
  const ViewHostOverrides({
    this.load,
    this.onActivate,
    this.onAction,
    this.knowsApp,
    this.watch,
    this.watchSignal,
    this.callNeuron,
    this.transcribe,
    this.talk,
    this.speak,
    this.storeSecret,
  });

  final NeuronLoader? load;
  final ValueChanged<ShellActivation>? onActivate;
  final NeuronAction? onAction;
  final bool Function(String app)? knowsApp;
  final Stream<void> Function(String kind, String name)? watch;
  final NeuronSignalWatcher? watchSignal;
  final NeuronMethodCaller? callNeuron;
  final VoiceTranscriber? transcribe;
  final VoiceTalker? talk;
  final VoiceSpeaker? speak;
  final SecretStore? storeSecret;

  ViewHostOverrides withoutWatch() => watch == null
      ? this
      : ViewHostOverrides(
          load: load,
          onActivate: onActivate,
          onAction: onAction,
          knowsApp: knowsApp,
          watchSignal: watchSignal,
          callNeuron: callNeuron,
          transcribe: transcribe,
          talk: talk,
          speak: speak,
          storeSecret: storeSecret,
        );
}

class ViewHost extends StatefulWidget {
  const ViewHost({
    super.key,
    required this.kind,
    required this.name,
    this.overrides,
    this.ancestors = const {},
    this.childDepth = 0,
    this.childAncestors = const {},
    this.actNeuron,
    this.childPath = '',
    this.childProps = const {},
    this.inlineChild = false,
    this.revision = 0,
    this.enabled = true,
    this.events,
    this.refreshEvery = const Duration(seconds: 2),
    this.signals,
    this.embedded = false,
  });

  final String kind, name;
  final ViewHostOverrides? overrides;
  final bool embedded;
  final bool inlineChild;
  final int childDepth;
  final Set<String> childAncestors;
  final String? actNeuron;
  final String childPath;
  final Map<String, dynamic> childProps;
  final Set<String> ancestors;
  final int revision;
  final bool enabled;
  final NeuronEventQueue? events;
  final Duration refreshEvery;

  @visibleForTesting
  static void Function(String name, NodeContext ctx)? debugOnContext;

  final Stream<List<JournalTailSignal>> Function()? signals;

  @override
  State<ViewHost> createState() => _ViewHostState();
}

class _ViewHostState extends State<ViewHost> {
  UiNodePayload? _payload;
  Object? _error;
  Timer? _timer, _resubscribe, _childReloadDelay;
  StreamSubscription<void>? _watch;
  String _watchedKind = '', _watchedName = '';
  int _watchGeneration = 0;
  bool _loading = false, _reloadAgain = false;
  int _generation = 0;
  late final NeuronEventQueue _events = widget.events ?? NeuronEventQueue();
  final GlobalKey _focusKey = GlobalKey();
  late String _focusTarget = '${widget.kind}:${widget.name}';
  Stream<List<JournalTailSignal>>? _signals;

  BrainSessionController? get _session => BrainSessionScope.readOf(context);
  ViewHostOverrides? get _overrides => widget.overrides;

  NeuronLoader get _effectiveLoad {
    final load = _overrides?.load ?? _session?.loadNode;
    assert(
      load != null,
      'ViewHost requires either ViewHostOverrides.load or an ancestor BrainSessionScope.',
    );
    return load!;
  }

  Stream<void> Function(String kind, String name)? get _effectiveWatch {
    final explicit = _overrides?.watch;
    if (explicit != null) return explicit;
    final session = _session;
    return session != null && session.hasNodeWatch ? session.watchNode : null;
  }

  NeuronSignalWatcher? get _effectiveWatchSignal =>
      _overrides?.watchSignal ?? _session?.watchSignal;
  NeuronMethodCaller? get _effectiveCallNeuron =>
      _overrides?.callNeuron ?? _session?.callNeuron;
  NeuronAction? get _effectiveOnAction =>
      _overrides?.onAction ?? _session?.sendAction;
  ValueChanged<ShellActivation>? get _effectiveOnActivate =>
      _overrides?.onActivate ?? _session?.activate;
  bool Function(String app) get _effectiveKnowsApp =>
      _overrides?.knowsApp ?? _session?.knowsApp ?? (_) => false;
  VoiceTranscriber? get _effectiveTranscribe =>
      _overrides?.transcribe ?? _session?.transcribe;
  VoiceTalker? get _effectiveTalk => _overrides?.talk ?? _session?.talk;
  VoiceSpeaker? get _effectiveSpeak => _overrides?.speak ?? _session?.speak;
  SecretStore? get _effectiveStoreSecret =>
      _overrides?.storeSecret ?? _session?.storeSecret;

  Stream<List<JournalTailSignal>>? get _brainSignals {
    final open = widget.signals;
    if (open == null) return null;
    return _signals ??= open().asBroadcastStream(
      onCancel: (subscription) => subscription.cancel(),
    );
  }

  void _applyState(VoidCallback fn) {
    if (mounted) setState(fn);
  }

  static void _mountChild(ViewHost host) {
    final root = host.actNeuron;
    if (root != null && host.childPath.isNotEmpty) {
      LiveChildNeurons.instance.mount(root, host.childPath);
    }
  }

  static void _unmountChild(ViewHost host) {
    final root = host.actNeuron;
    if (root != null && host.childPath.isNotEmpty) {
      LiveChildNeurons.instance.unmount(root, host.childPath);
    }
  }

  @override
  void initState() {
    super.initState();
    FocusRegistry.instance.register(_focusTarget, _focusKey);
    _mountChild(widget);
    _events.addListener(_reload);
    _reload();
    final watch = _effectiveWatch;
    if (watch == null) {
      _timer = Timer.periodic(widget.refreshEvery, (_) => _reload());
    } else {
      final initial = _initialWatchTarget();
      _subscribe(watch, initial.$1, initial.$2);
    }
  }

  @override
  void didUpdateWidget(ViewHost old) {
    super.didUpdateWidget(old);
    final moved = old.name != widget.name || old.kind != widget.kind;
    if (old.actNeuron != widget.actNeuron ||
        old.childPath != widget.childPath) {
      _unmountChild(old);
      _mountChild(widget);
    }
    if (moved) {
      _generation++;
      _payload = null;
      _error = null;
      FocusRegistry.instance.unregister(_focusTarget, _focusKey);
      _focusTarget = '${widget.kind}:${widget.name}';
      FocusRegistry.instance.register(_focusTarget, _focusKey);
    }
    if (moved || old.revision != widget.revision) _reload();
    final watchChanged =
        old.overrides?.watch != widget.overrides?.watch ||
        old.actNeuron != widget.actNeuron;
    if (moved || watchChanged) {
      _timer?.cancel();
      _timer = null;
      final watch = _effectiveWatch;
      if (watch == null) {
        _resubscribe?.cancel();
        _resubscribe = null;
        _watchGeneration++;
        _watch?.cancel();
        _watch = null;
        _watchedKind = '';
        _watchedName = '';
        _timer = Timer.periodic(widget.refreshEvery, (_) => _reload());
      } else {
        final initial = _initialWatchTarget();
        _subscribe(watch, initial.$1, initial.$2);
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final content = KeyedSubtree(key: _focusKey, child: _content(context));
    return widget.childPath.isEmpty
        ? content
        : Semantics(
            identifier: 'child:${widget.childPath}',
            container: true,
            explicitChildNodes: true,
            child: content,
          );
  }

  @override
  void dispose() {
    FocusRegistry.instance.unregister(_focusTarget, _focusKey);
    _unmountChild(widget);
    _timer?.cancel();
    _resubscribe?.cancel();
    _childReloadDelay?.cancel();
    _watchGeneration++;
    _watch?.cancel();
    _events.removeListener(_reload);
    if (widget.events == null) _events.dispose();
    super.dispose();
  }
}
