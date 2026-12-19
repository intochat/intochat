import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../features/browser/ui_web_browser.dart';
import '../components/workspace/ui_workspace_components.dart';
import '../core/friendly_error_formatter.dart';
import '../core/neuron_method_caller.dart';
import '../focus_registry.dart';
import '../nodes/data/brain_scene.dart';
import '../nodes/feedback/empty_and_error_nodes.dart';
import '../nodes/core/neuron_ref.dart';
import '../nodes/node_context.dart';
import '../nodes/core/node_renderer.dart';
import '../primitives/feedback/error_boundary_card.dart';
import '../runtime/models/models.dart';
import 'brain_session_controller.dart';
import 'child_route.dart';
import 'live_child_neurons.dart';
import 'shell_activation.dart';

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

  String? _childWatchRoot() {
    final act = widget.actNeuron?.trim();
    if (act != null && act.isNotEmpty) return act;
    final idx = widget.name.indexOf('/children/');
    if (idx > 0) return widget.name.substring(0, idx);
    return null;
  }

  (String, String) _initialWatchTarget() {
    if (widget.kind == 'child') {
      final root = _childWatchRoot();
      final key = root == null
          ? null
          : IntoChatOSUiClient.screenNeuronKey('', root);
      if (key != null) return ('screen', key);
      if (root != null && root.isNotEmpty) return ('view', root);
    }
    if (widget.kind == 'screen' ||
        (widget.kind == 'view' &&
            IntoChatOSUiClient.isExplicitScreenAddress(widget.name))) {
      final key =
          IntoChatOSUiClient.screenNeuronKey('', widget.name) ??
          widget.name.trim();
      return ('screen', key);
    }
    return (widget.kind, widget.name);
  }

  void _syncWatchForPayload(UiNodePayload payload) {
    final watch = _effectiveWatch;
    if (watch == null ||
        (widget.kind != 'view' &&
            widget.kind != 'screen' &&
            widget.kind != 'child')) {
      return;
    }
    if (payload is! PublishedViewPayload) return;
    final targetName = widget.kind == 'child'
        ? (_childWatchRoot() ?? widget.name)
        : widget.name;
    final isScreen =
        payload.isScreenView ||
        widget.kind == 'screen' ||
        IntoChatOSUiClient.isExplicitScreenAddress(targetName);
    if (!isScreen) return;
    final screenKey = IntoChatOSUiClient.screenNeuronKey(
      '',
      targetName,
      alias: widget.kind == 'child' ? null : payload.alias,
    );
    if (screenKey == null) return;
    if (_watchedKind == 'screen' && _watchedName == screenKey) return;
    _subscribe(watch, 'screen', screenKey);
  }

  void _subscribe(
    Stream<void> Function(String, String) watch,
    String kind,
    String name,
  ) {
    _resubscribe?.cancel();
    _resubscribe = null;
    _childReloadDelay?.cancel();
    _childReloadDelay = null;
    _watch?.cancel();
    _watchedKind = kind;
    _watchedName = name;
    final subGeneration = ++_watchGeneration;
    _watch = watch(kind, name).listen(
      (_) {
        if (widget.kind == 'child' && _overrides?.watch == null) {
          _reload();
          _childReloadDelay?.cancel();
          _childReloadDelay = Timer(const Duration(milliseconds: 60), () {
            _childReloadDelay = null;
            if (mounted) _reload();
          });
        } else {
          _reload();
        }
      },
      onError: (Object _) => _reopen(watch, subGeneration),
      onDone: () => _reopen(watch, subGeneration),
    );
  }

  void _reopen(Stream<void> Function(String, String) watch, int subGeneration) {
    if (!mounted || subGeneration != _watchGeneration || _resubscribe != null) {
      return;
    }
    _resubscribe = Timer(widget.refreshEvery, () {
      _resubscribe = null;
      if (!mounted || subGeneration != _watchGeneration) return;
      _reload();
      _subscribe(watch, _watchedKind, _watchedName);
    });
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

  static bool _isTransientChildLoadError(Object error) {
    if (error is TimeoutException) return true;
    if (error is UiRequestException) {
      return error.statusCode == 409 ||
          error.statusCode == 503 ||
          error.statusCode == 408;
    }
    return false;
  }

  bool get _hasValidHostTarget =>
      widget.kind.trim().isNotEmpty && widget.name.trim().isNotEmpty;

  bool _isActionAllowed(UiAction action) => switch (action) {
    ActAction(:final neuron, :final target, :final signal) =>
      neuron.trim().isNotEmpty &&
          target.trim().isNotEmpty &&
          signal.trim().isNotEmpty,
    ConfirmationAction(:final planId) =>
      !widget.embedded &&
          widget.kind == 'confirmation' &&
          planId.trim().isNotEmpty,
    WebBrowserAction(:final name) => name.trim().isNotEmpty,
  };

  Future<void> _reload() async {
    if (!_hasValidHostTarget) return;
    if (_events.pending > 0) return;
    if (_loading) {
      _reloadAgain = true;
      return;
    }
    _loading = true;
    final generation = _generation;
    final version = _events.version;
    try {
      UiNodePayload payload;
      try {
        payload = await _effectiveLoad(widget.kind, widget.name);
      } catch (firstError) {
        if (widget.kind == 'child' &&
            _isTransientChildLoadError(firstError) &&
            mounted &&
            generation == _generation &&
            version == _events.version) {
          await Future<void>.delayed(const Duration(milliseconds: 150));
          if (!mounted ||
              generation != _generation ||
              version != _events.version) {
            return;
          }
          payload = await _effectiveLoad(widget.kind, widget.name);
        } else {
          rethrow;
        }
      }
      if (mounted && generation == _generation && version == _events.version) {
        setState(() {
          _payload = payload;
          _error = null;
        });
        _syncWatchForPayload(payload);
      }
    } catch (error) {
      if (mounted &&
          generation == _generation &&
          version == _events.version &&
          (_payload == null ||
              (error is UiRequestException &&
                  (error.statusCode == 401 || error.statusCode == 403)))) {
        setState(() {
          _payload = null;
          _error = error;
        });
      }
    } finally {
      _loading = false;
      if (mounted && _reloadAgain) {
        _reloadAgain = false;
        unawaited(_reload());
      }
    }
  }

  Future<Object?> _dispatch(UiAction action) async {
    final send = _effectiveOnAction;
    if (!widget.enabled || send == null || !_isActionAllowed(action)) {
      return null;
    }
    try {
      return await _events.dispatch(send, action);
    } catch (error) {
      final stale =
          error is UiRequestException &&
          error.statusCode == 409 &&
          error.status == 'stale';
      unawaited(_reload());
      if (mounted && !stale) {
        ScaffoldMessenger.maybeOf(context)?.showSnackBar(
          SnackBar(content: Text('Could not save change: $error')),
        );
      }
      rethrow;
    }
  }

  Widget _child(UiViewRef child, {Key? key}) => ViewHost(
    key: key ?? ValueKey('${child.kind}:${child.name}'),
    kind: child.kind,
    name: child.name,
    overrides: _overrides,
    events: _events,
    refreshEvery: widget.refreshEvery,
    ancestors: {...widget.ancestors, '${widget.kind}:${widget.name}'},
    childDepth: widget.childDepth,
    childAncestors: widget.childAncestors,
    revision: widget.revision,
    enabled: widget.enabled,
    embedded: true,
  );

  static const _referable = {'viewport', 'webbrowser'};

  Widget? _buildReference(
    String rawKind,
    String rawName,
    String identity,
    Set<String> activeChildAncestors,
    Map<String, dynamic> props,
  ) {
    final kind = rawKind.trim().toLowerCase();
    if (kind == 'confirmation') return null;

    if (_referable.contains(kind)) {
      if (NodeContracts.tryResolve(kind) == null) return null;
      final childHost = _child(UiViewRef(kind: kind, name: rawName));
      return LayoutBuilder(
        builder: (context, constraints) =>
            constraints.hasBoundedHeight && constraints.maxHeight.isFinite
            ? SizedBox.expand(child: childHost)
            : SizedBox(height: 480, child: childHost),
      );
    }

    if (!isEmbedRefKind(kind)) return null;

    final trimmedUri = rawName.trim();
    if (trimmedUri.isEmpty) return null;

    final isChild = isScreenChild(kind, trimmedUri);
    final root =
        widget.actNeuron ??
        (widget.name.endsWith('/view')
            ? widget.name.substring(0, widget.name.length - 5)
            : widget.name);
    final childKey = isChild ? trimmedUri : '';
    if (isChild && !isChildKey(childKey)) return null;
    final childPath = !isChild
        ? ''
        : widget.childPath.isEmpty
        ? childKey
        : '${widget.childPath}/$childKey';
    final resolvedName = isChild
        ? '$root/children/$childPath'
        : resolveEmbedTargetName(
            parentView: widget.name,
            refKind: kind,
            neuronUri: trimmedUri,
          );
    if (resolvedName.isEmpty || NodeContracts.tryResolve('view') == null) {
      return null;
    }

    final targetIdentity = '${isChild ? 'child' : 'view'}:$resolvedName';
    if (activeChildAncestors.contains(resolvedName) ||
        (!isChild && activeChildAncestors.contains(trimmedUri)) ||
        widget.ancestors.contains(targetIdentity)) {
      return EmbedGuardNotice(
        neuronUri: rawName,
        message: 'This component cannot be displayed.',
      );
    }
    if (widget.childDepth >= maxEmbedDepth) {
      return EmbedGuardNotice(
        neuronUri: rawName,
        message: 'Nested view limit reached.',
      );
    }

    final forwarded = _overrides;
    return ViewHost(
      key: ValueKey('child:$resolvedName'),
      actNeuron: isChild ? root : null,
      childPath: childPath,
      childProps: props,
      kind: isChild ? 'child' : 'view',
      name: resolvedName,
      overrides: forwarded,
      events: _events,
      refreshEvery: widget.refreshEvery,
      ancestors: {...widget.ancestors, identity},
      childDepth: widget.childDepth + 1,
      childAncestors: {...activeChildAncestors, resolvedName},
      revision: widget.revision,
      enabled: widget.enabled,
      embedded: true,
      inlineChild: true,
    );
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

  Widget _content(BuildContext context) {
    if (!_hasValidHostTarget) {
      return widget.inlineChild
          ? EmbedGuardNotice(
              neuronUri: widget.name,
              message: 'This component cannot be displayed.',
            )
          : const Center(child: Text('This component cannot be displayed.'));
    }
    final identity = '${widget.kind}:${widget.name}';
    if (widget.ancestors.contains(identity) || widget.ancestors.length >= 16) {
      return widget.inlineChild
          ? EmbedGuardNotice(
              neuronUri: widget.name,
              message: 'This component cannot be displayed.',
            )
          : const Center(child: Text('This component cannot be displayed.'));
    }
    if (widget.inlineChild && widget.childDepth > maxEmbedDepth) {
      return EmbedGuardNotice(
        neuronUri: widget.name,
        message: 'Nested view limit reached.',
      );
    }

    final payload = _payload;
    if (payload == null) {
      return _ReadState(
        viewName: widget.name,
        inlineChild: widget.inlineChild,
        error: _error,
        state: WindowState(
          _error == null ? WindowStatus.loading : WindowStatus.failed,
        ),
        onRetry: _error == null ? null : _reload,
      );
    }
    final action = _effectiveOnAction;
    final enabled =
        widget.enabled &&
        action != null &&
        !(widget.kind == 'confirmation' && widget.embedded);
    return switch (payload) {
      PublishedViewPayload(:final view, :final generation) =>
        _buildPublishedView(
          view: view,
          generation: generation,
          identity: identity,
          action: action,
          enabled: enabled,
        ),
      ViewportPayload(:final root, :final error) => _buildViewport(
        context,
        root: root,
        error: error,
      ),
      WebBrowserPayload() => _buildWebBrowser(payload, action),
      ConnectPayload(:final root) =>
        root == null
            ? const Center(child: Text('This component cannot be displayed.'))
            : _child(root),
      ErrorPayload(:final error) => Center(
        child: Text(
          error.isEmpty ? 'This component cannot be displayed.' : error,
        ),
      ),
    };
  }

  Widget _buildPublishedView({
    required AppView? view,
    required int generation,
    required String identity,
    required NeuronAction? action,
    required bool enabled,
  }) {
    if (view == null) {
      return Center(
        child: Semantics(
          liveRegion: true,
          child: const Text('Preparing this view'),
        ),
      );
    }
    final activeChildAncestors = {...widget.childAncestors, widget.name};
    final ctx = NodeContext(
      view: widget.name,
      generation: generation,
      send: action == null ? null : _dispatch,
      load: _effectiveLoad,
      reload: _reload,
      watch: _effectiveWatch,
      watchSignal: _effectiveWatchSignal,
      callNeuron: _effectiveCallNeuron,
      onActivate: _effectiveOnActivate,
      knowsApp: _effectiveKnowsApp,
      reference: (kind, name, props) =>
          _buildReference(kind, name, identity, activeChildAncestors, props),
      confirmation: widget.kind == 'confirmation' && !widget.embedded,
      enabled: enabled,
      childDepth: widget.childDepth,
      childAncestors: activeChildAncestors,
      actNeuron: widget.actNeuron,
      childPath: widget.childPath,
      childProps: widget.childProps,
      transcribe: _effectiveTranscribe,
      talk: _effectiveTalk,
      speak: _effectiveSpeak,
      fetchAttachment: _session?.fetchAttachment,
      uploadAttachment: _session?.uploadAttachment,
      storeSecret: _effectiveStoreSecret,
    );
    ViewHost.debugOnContext?.call(widget.name, ctx);
    final fills = NodeRenderer.fills(view.root);
    final renderedView = FocusTraversalGroup(
      policy: OrderedTraversalPolicy(),
      child: NodeRenderer.view(view, ctx),
    );
    final rendered = fills
        ? LayoutBuilder(
            builder: (context, constraints) => constraints.hasBoundedHeight
                ? SizedBox.expand(child: renderedView)
                : SizedBox(
                    height: widget.inlineChild ? 420 : 560,
                    child: renderedView,
                  ),
          )
        : widget.inlineChild
        ? renderedView
        : SingleChildScrollView(primary: false, child: renderedView);
    final signals = _brainSignals;
    return signals == null
        ? rendered
        : BrainSignals(signals: signals, child: rendered);
  }

  Widget _buildViewport(
    BuildContext context, {
    required UiViewRef? root,
    required String? error,
  }) {
    if (root != null) {
      final motion = UiMotion(
        contentKey: '${root.kind}:${root.name}',
        child: _child(root),
      );
      if (error != null && error.isNotEmpty) {
        return Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Padding(
              padding: const EdgeInsets.all(8),
              child: Text(
                error,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: TextStyle(color: Theme.of(context).colorScheme.error),
              ),
            ),
            Expanded(child: motion),
          ],
        );
      }
      return motion;
    }
    final detail = (error != null && error.trim().isNotEmpty)
        ? error.trim()
        : 'The requested surface could not be loaded or is no longer installed.';
    return _ViewportUnavailableCard(detail: detail, onReload: _reload);
  }

  Widget _buildWebBrowser(WebBrowserPayload payload, NeuronAction? action) {
    if (action == null) {
      return Center(
        child: Padding(
          padding: const EdgeInsets.all(16),
          child: Text(
            payload.title,
            textAlign: TextAlign.center,
            style: const TextStyle(fontWeight: FontWeight.w600),
          ),
        ),
      );
    }
    final isLocalWasmStudio = payload.uri.trim().startsWith('/artcraft/');
    return UiWebBrowser(
      part: UiWebBrowserPart(
        name: widget.name,
        uri: payload.uri,
        title: payload.title,
      ),
      height: null,
      connection: isLocalWasmStudio ? '' : payload.connection,
      error: isLocalWasmStudio ? '' : payload.error,
      actualUrl: isLocalWasmStudio ? '' : payload.actualUrl,
      onConnect: isLocalWasmStudio
          ? null
          : (port, sessionId) => action(
              WebBrowserConnectAction(
                name: widget.name,
                port: port,
                sessionId: sessionId,
              ),
            ),
      onDisconnect: isLocalWasmStudio
          ? null
          : (sessionId) => action(
              WebBrowserDisconnectAction(
                name: widget.name,
                sessionId: sessionId,
              ),
            ),
      onUnavailable: isLocalWasmStudio
          ? null
          : (reason) => action(
              WebBrowserUnavailableAction(name: widget.name, reason: reason),
            ),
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

class _ReadState extends StatelessWidget {
  const _ReadState({
    required this.viewName,
    required this.state,
    this.inlineChild = false,
    this.error,
    this.onRetry,
  });

  final String viewName;
  final WindowState state;
  final bool inlineChild;
  final Object? error;
  final VoidCallback? onRetry;

  String get _shortLabel {
    final trimmed = viewName.trim();
    if (trimmed.isEmpty) return 'component';
    final slash = trimmed.lastIndexOf('/');
    final tail = slash >= 0 && slash + 1 < trimmed.length
        ? trimmed.substring(slash + 1)
        : trimmed;
    return tail == 'view' ? 'view' : tail;
  }

  @override
  Widget build(BuildContext context) {
    if (state.status == WindowStatus.loading) {
      final skeleton = EmbedSkeleton(compact: inlineChild);
      return inlineChild
          ? skeleton
          : Center(
              child: ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: 420),
                child: skeleton,
              ),
            );
    }

    final friendly = FriendlyErrorFormatter.format(
      error ?? 'The server did not return a view.',
      action: 'load $_shortLabel',
    );

    if (!inlineChild) {
      return Center(
        child: Padding(
          padding: const EdgeInsets.all(16),
          child: UiErrorBoundaryCard(
            title: 'Could not load $_shortLabel',
            message: friendly.summary,
            detail: friendly.technicalDetails,
            retryLabel: 'Retry',
            onRetry: onRetry,
          ),
        ),
      );
    }

    final errorNode = ErrorLineNode(
      what: 'Could not load $_shortLabel',
      detail: friendly.summary,
      action: onRetry == null
          ? null
          : const ButtonNode(
              key: 'retry',
              label: 'Retry',
              command: null,
              intent: null,
              enabled: true,
              tone: 'neutral',
              automationName: 'Retry',
              tooltip: null,
              visible: true,
              style: 'secondary',
              icon: null,
              small: true,
              variant: ButtonVariant.secondary,
              size: ControlSize.sm,
              loading: false,
              leading: null,
              trailing: null,
            ),
    );
    final retryCtx = NodeContext(
      view: viewName,
      send: onRetry == null ? null : (_) async => null,
    );
    final line = ErrorLineView(
      node: errorNode,
      ctx: retryCtx,
      onAction: onRetry,
    );
    return line;
  }
}

class _ViewportUnavailableCard extends StatelessWidget {
  const _ViewportUnavailableCard({
    required this.detail,
    required this.onReload,
  });

  final String detail;
  final VoidCallback onReload;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final colors = theme.colorScheme;
    return Center(
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 420),
        child: Container(
          margin: const EdgeInsets.all(24),
          padding: const EdgeInsets.all(20),
          decoration: BoxDecoration(
            color: colors.surface,
            borderRadius: BorderRadius.circular(12),
            border: Border.all(color: colors.outlineVariant),
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Row(
                children: [
                  Icon(
                    Icons.layers_clear_outlined,
                    size: 20,
                    color: colors.onSurfaceVariant,
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: Text(
                      'This app view is unavailable',
                      style: theme.textTheme.titleSmall?.copyWith(
                        fontWeight: FontWeight.w600,
                        color: colors.onSurface,
                      ),
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 8),
              Text(
                detail,
                style: theme.textTheme.bodySmall?.copyWith(
                  color: colors.onSurfaceVariant,
                ),
              ),
              const SizedBox(height: 16),
              OutlinedButton.icon(
                onPressed: onReload,
                icon: const Icon(Icons.refresh, size: 16),
                label: const Text('Reload'),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
