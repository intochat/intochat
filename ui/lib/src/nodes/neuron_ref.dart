import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../theme/ui_colors.dart';
import '../theme/ui_theme.dart';
import '../theme/ui_tokens.dart';
import '../theme/wire_node_values.dart';
import '../composition/child_route.dart';
import '../composition/live_child_neurons.dart';
import 'control_views.dart';
import 'node_common.dart' show keyedControl;
import 'node_context.dart';

/// Maximum nested `NeuronRef` composition depth before halting recursion.
const int maxEmbedDepth = 4;

/// Returns true when [refKind] denotes an embeddable live `ViewHost` child
/// (`"view"`, `"child"`, `"app"`, `"unit"`, or `""`), excluding `"browser"`,
/// `"webbrowser"`, `"viewport"`, and `"confirmation"`.
bool isEmbedRefKind(String refKind) => isEmbedNeuronRefKind(refKind);

/// Normalizes a `NeuronRef` [neuronUri] into the target `view` neuron name
/// relative to [parentView]'s brain scope when needed.
String resolveEmbedTargetName({
  required String parentView,
  required String refKind,
  required String neuronUri,
}) {
  var uri = neuronUri.trim();
  if (uri.startsWith('neuron://')) {
    uri = uri.substring('neuron://'.length);
  }
  if (uri.isEmpty) return uri;

  final String brain;
  final appsIdx = parentView.indexOf('/apps/');
  if (appsIdx > 0) {
    brain = parentView.substring(0, appsIdx);
  } else {
    final slashIdx = parentView.indexOf('/');
    brain = slashIdx > 0 ? parentView.substring(0, slashIdx) : '';
  }

  if (brain.isEmpty || uri.startsWith('$brain/')) {
    return uri;
  }

  if (isAppNeuronRefKind(refKind) && !uri.contains('/')) {
    return '$brain/apps/$uri/view';
  }
  if (!uri.contains('/') ||
      uri.startsWith('apps/') ||
      uri.startsWith('units/') ||
      uri.startsWith('views/')) {
    return '$brain/$uri';
  }
  return uri;
}

/// A live neuron surface (a nested child or embedded view, a `viewport`, or a `webbrowser`)
/// hosted in place; without a host (or for `confirmation`), its display-only URI chip.
Widget renderNeuronRef(NeuronRefNode node, NodeContext ctx) {
  final rawUri = node.neuronUri.trim();
  if (isEmbedRefKind(node.refKind) && rawUri.isNotEmpty) {
    final resolved = resolveEmbedTargetName(
      parentView: ctx.view,
      refKind: node.refKind,
      neuronUri: rawUri,
    );
    // A `child` names only its key: its host guards cycles by key path.
    final keyed = isScreenChild(node.refKind, rawUri);
    if (!keyed &&
        (ctx.childAncestors.contains(rawUri) ||
            ctx.childAncestors.contains(resolved) ||
            resolved == ctx.view)) {
      return EmbedGuardNotice(
        neuronUri: node.neuronUri,
        message: 'This component cannot be displayed.',
      );
    }
    if (ctx.childDepth >= maxEmbedDepth) {
      return EmbedGuardNotice(
        neuronUri: node.neuronUri,
        message: 'Nested view limit reached.',
      );
    }
  }

  final props = node.props;
  final propsMap = props is Map
      ? Map<String, dynamic>.from(props)
      : const <String, dynamic>{};

  // Zero-latency synchronous fast-path for controlled UI ControlNeurons:
  // When a `child` carries its `neuronType` and controlled props (so the parent
  // already decided the drawn value), render on Frame 1 with zero HTTP round-trip
  // or EmbedSkeleton flicker, while keeping LiveChildNeurons registration,
  // `flt-semantics-identifier="child:<path>"`, and `POST /act` routing identical!
  final fastChild = _tryRenderControlledChildFastPath(
    node: node,
    rawUri: rawUri,
    propsMap: propsMap,
    ctx: ctx,
  );
  if (fastChild != null) return fastChild;

  return ctx.reference?.call(
        node.refKind,
        node.neuronUri,
        propsMap,
      ) ??
      _NeuronUriChip(neuronUri: node.neuronUri);
}

String _extractChildKey(String rawUri) {
  if (isChildKey(rawUri)) return rawUri;
  final slash = rawUri.lastIndexOf('/');
  if (slash > 0 && slash + 1 < rawUri.length) {
    final tail = rawUri.substring(slash + 1);
    if (isChildKey(tail)) return tail;
  }
  return '';
}

Widget? _tryRenderControlledChildFastPath({
  required NeuronRefNode node,
  required String rawUri,
  required Map<String, dynamic> propsMap,
  required NodeContext ctx,
}) {
  if (node.refKind != 'child') return null;
  final type = node.neuronType?.trim() ?? '';
  if (type.isEmpty || propsMap.isEmpty) return null;
  final childKey = _extractChildKey(rawUri);
  if (childKey.isEmpty) return null;

  final nextChildPath = ctx.childPath.isEmpty
      ? childKey
      : '${ctx.childPath}/$childKey';
  final root = ctx.neuron;
  final childCtx = NodeContext(
    view: '$root/children/$nextChildPath',
    generation: ctx.generation,
    send: ctx.send,
    load: ctx.load,
    reload: ctx.reload,
    watch: ctx.watch,
    watchSignal: ctx.watchSignal,
    callNeuron: ctx.callNeuron,
    onActivate: ctx.onActivate,
    knowsApp: ctx.knowsApp,
    reference: ctx.reference,
    events: ctx.events,
    confirmation: false,
    enabled: ctx.enabled,
    depth: ctx.depth + 1,
    childDepth: ctx.childDepth + 1,
    childAncestors: {...ctx.childAncestors, '$root/children/$nextChildPath'},
    actNeuron: root,
    childPath: nextChildPath,
    transcribe: ctx.transcribe,
    talk: ctx.talk,
    speak: ctx.speak,
    fetchAttachment: ctx.fetchAttachment,
    uploadAttachment: ctx.uploadAttachment,
    sendWithAttachments: ctx.sendWithAttachments,
    storeSecret: ctx.storeSecret,
    createAudioOut: ctx.createAudioOut,
    createMicStream: ctx.createMicStream,
    childProps: propsMap,
  );

  final Widget? rendered = switch (type) {
    'control.button' => keyedControl(
      childKey,
      renderButtonView(ButtonViewNode(key: childKey, clickCount: 0), childCtx),
    ),
    'control.checkBox' when propsMap['isOn'] is bool => keyedControl(
      childKey,
      renderCheckBoxView(
        CheckBoxViewNode(key: childKey, isOn: propsMap['isOn'] as bool),
        childCtx,
      ),
    ),
    'control.toggleSwitch' when propsMap['isOn'] is bool => keyedControl(
      childKey,
      renderToggleSwitchView(
        ToggleSwitchViewNode(key: childKey, isOn: propsMap['isOn'] as bool),
        childCtx,
      ),
    ),
    'control.tabStrip' when propsMap['selectedId'] is String => keyedControl(
      childKey,
      renderTabStripView(
        TabStripViewNode(
          key: childKey,
          selectedId: propsMap['selectedId'] as String,
        ),
        childCtx,
      ),
    ),
    'control.comboBox' when propsMap['selectedId'] is String => keyedControl(
      childKey,
      renderComboBoxView(
        ComboBoxViewNode(
          key: childKey,
          selectedId: propsMap['selectedId'] as String,
        ),
        childCtx,
      ),
    ),
    'control.listBox'
        when propsMap['selectedId'] is String ||
            propsMap['selectionMode'] == 'None' ||
            propsMap['onSelect'] != null =>
      keyedControl(
        childKey,
        renderListBoxView(
          ListBoxViewNode(
            key: childKey,
            selectedId: propsMap['selectedId'] as String?,
          ),
          childCtx,
        ),
      ),
    'control.searchBox'
        when propsMap['value'] is String || propsMap['onSearch'] != null =>
      keyedControl(
        childKey,
        renderSearchBoxView(
          SearchBoxViewNode(
            key: childKey,
            query: (propsMap['value'] as String?) ?? '',
          ),
          childCtx,
        ),
      ),
    'control.slider' when propsMap['value'] is num => keyedControl(
      childKey,
      renderSliderView(
        SliderViewNode(
          key: childKey,
          value: (propsMap['value'] as num).toDouble(),
        ),
        childCtx,
      ),
    ),
    _ => null,
  };

  if (rendered == null) return null;
  return _LiveChildMountTracker(
    key: ValueKey('fast-child:$root/$nextChildPath'),
    root: root,
    childPath: nextChildPath,
    child: Semantics(
      identifier: 'child:$nextChildPath',
      container: true,
      explicitChildNodes: true,
      child: rendered,
    ),
  );
}

class _LiveChildMountTracker extends StatefulWidget {
  const _LiveChildMountTracker({
    super.key,
    required this.root,
    required this.childPath,
    required this.child,
  });

  final String root;
  final String childPath;
  final Widget child;

  @override
  State<_LiveChildMountTracker> createState() => _LiveChildMountTrackerState();
}

class _LiveChildMountTrackerState extends State<_LiveChildMountTracker> {
  @override
  void initState() {
    super.initState();
    LiveChildNeurons.instance.mount(widget.root, widget.childPath);
  }

  @override
  void didUpdateWidget(covariant _LiveChildMountTracker oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.root != widget.root ||
        oldWidget.childPath != widget.childPath) {
      LiveChildNeurons.instance.unmount(oldWidget.root, oldWidget.childPath);
      LiveChildNeurons.instance.mount(widget.root, widget.childPath);
    }
  }

  @override
  void dispose() {
    LiveChildNeurons.instance.unmount(widget.root, widget.childPath);
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => widget.child;
}

class _NeuronUriChip extends StatelessWidget {
  const _NeuronUriChip({required this.neuronUri});

  final String neuronUri;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 2),
      decoration: BoxDecoration(
        color: c.recessed,
        borderRadius: BorderRadius.circular(tokens.xs),
        border: Border.all(color: c.hairline),
      ),
      child: SelectableText(
        neuronUri,
        style: UiType.tabularStyle(
          12,
          weight: FontWeight.w600,
          color: c.accent,
        ).copyWith(letterSpacing: -0.1),
      ),
    );
  }
}

/// Non-recursive notice rendered when a `NeuronRef` child hits a cycle or
/// exceeds [maxEmbedDepth].
class EmbedGuardNotice extends StatelessWidget {
  const EmbedGuardNotice({
    super.key,
    required this.neuronUri,
    required this.message,
  });

  final String neuronUri;
  final String message;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Container(
      key: ValueKey('embed-guard:$neuronUri'),
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        borderRadius: BorderRadius.circular(tokens.sm),
        border: Border.all(color: c.borderHairline),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(LucideIcons.triangleAlert, size: 14, color: c.textMuted),
          const SizedBox(width: 8),
          Flexible(
            child: Text(
              message,
              style: UiType.textStyle(12.5, color: c.textMuted),
            ),
          ),
        ],
      ),
    );
  }
}

/// Warm `surfaceSunk` skeleton shimmer (`DESIGN.md` §2.1 & §7: 1100 ms opacity
/// pulse, static under reduced motion or widget test bindings).
class EmbedSkeleton extends StatefulWidget {
  const EmbedSkeleton({super.key, this.compact = false});

  final bool compact;

  @override
  State<EmbedSkeleton> createState() => _EmbedSkeletonState();
}

class _EmbedSkeletonState extends State<EmbedSkeleton>
    with SingleTickerProviderStateMixin {
  late final AnimationController _controller = AnimationController(
    vsync: this,
    duration: UiTokens.defaults.skeleton,
  );

  bool get _isTestBinding =>
      WidgetsBinding.instance.runtimeType.toString().contains('Test');

  @override
  void initState() {
    super.initState();
    if (!_isTestBinding) {
      _controller.repeat(reverse: true);
    } else {
      _controller.value = 0.75;
    }
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    final disable = MediaQuery.maybeDisableAnimationsOf(context) ?? false;
    if (disable || _isTestBinding) {
      if (_controller.isAnimating) _controller.stop();
      _controller.value = 0.75;
    } else if (!_controller.isAnimating) {
      _controller.repeat(reverse: true);
    }
  }

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final barFactors = widget.compact
        ? const <double>[0.58, 0.36]
        : const <double>[0.45, 0.82, 0.64];

    // In a row the skeleton has no width to take fractions of; it takes a fixed one.
    return LayoutBuilder(
      builder: (context, constraints) => constraints.hasBoundedWidth
          ? _skeleton(c, tokens, barFactors)
          : SizedBox(width: 280, child: _skeleton(c, tokens, barFactors)),
    );
  }

  Widget _skeleton(UiColors c, UiTokens tokens, List<double> barFactors) {
    return Semantics(
      label: 'Loading view',
      child: AnimatedBuilder(
        animation: _controller,
        builder: (context, child) =>
            Opacity(opacity: 0.45 + (_controller.value * 0.55), child: child),
        child: Container(
          key: const ValueKey('embed-skeleton'),
          padding: EdgeInsets.symmetric(
            horizontal: widget.compact ? 12 : 16,
            vertical: widget.compact ? 10 : 14,
          ),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(tokens.card),
            border: Border.all(color: c.borderHairline),
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              for (var i = 0; i < barFactors.length; i++) ...[
                if (i > 0) const SizedBox(height: 8),
                FractionallySizedBox(
                  alignment: Alignment.centerLeft,
                  widthFactor: barFactors[i],
                  child: Container(
                    height: i == 0 ? 12 : 10,
                    decoration: BoxDecoration(
                      color: c.surfaceSunk,
                      borderRadius: BorderRadius.circular(tokens.xs),
                    ),
                  ),
                ),
              ],
            ],
          ),
        ),
      ),
    );
  }
}
