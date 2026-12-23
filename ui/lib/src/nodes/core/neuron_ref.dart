import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../wire/wire.dart';
import '../../composition/child_route.dart';
import '../controls/form_view.dart';
import '../controls/toggle_and_button_views.dart';
import '../controls/selection_control_views.dart';
import '../controls/slider_view.dart';
import '../controls/search_box_view.dart';
import 'node_common.dart' show keyedControl;
import '../node_context.dart';
part 'neuron_ref_widgets.dart';

const int maxEmbedDepth = 4;

bool isEmbedRefKind(String refKind) => isEmbedNeuronRefKind(refKind);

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

Widget renderNeuronRef(NeuronRefNode node, NodeContext ctx) {
  final rawUri = node.neuronUri.trim();
  if (isEmbedRefKind(node.refKind) && rawUri.isNotEmpty) {
    final resolved = resolveEmbedTargetName(
      parentView: ctx.view,
      refKind: node.refKind,
      neuronUri: rawUri,
    );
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

  final fastChild = _tryRenderControlledChildFastPath(
    node: node,
    rawUri: rawUri,
    propsMap: propsMap,
    ctx: ctx,
  );
  if (fastChild != null) return fastChild;

  return ctx.reference?.call(node.refKind, node.neuronUri, propsMap) ??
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
  if (!isChildNeuronRefKind(node.refKind)) return null;
  final fastKind = parseFastChildControlKind(node.neuronType, propsMap);
  if (fastKind == null) return null;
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
    sendSignal: ctx.sendSignal,
    askSignal: ctx.askSignal,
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

  final Widget rendered = switch (fastKind) {
    FastChildControlKind.button => keyedControl(
      childKey,
      renderButtonView(ButtonViewNode(key: childKey, clickCount: 0), childCtx),
    ),
    FastChildControlKind.checkBox => keyedControl(
      childKey,
      renderCheckBoxView(
        CheckBoxViewNode(key: childKey, isOn: propsMap['isOn'] as bool),
        childCtx,
      ),
    ),
    FastChildControlKind.toggleSwitch => keyedControl(
      childKey,
      renderToggleSwitchView(
        ToggleSwitchViewNode(key: childKey, isOn: propsMap['isOn'] as bool),
        childCtx,
      ),
    ),
    FastChildControlKind.tabStrip => keyedControl(
      childKey,
      renderTabStripView(
        TabStripViewNode(
          key: childKey,
          selectedId: propsMap['selectedId'] as String,
        ),
        childCtx,
      ),
    ),
    FastChildControlKind.comboBox => keyedControl(
      childKey,
      renderComboBoxView(
        ComboBoxViewNode(
          key: childKey,
          selectedId: propsMap['selectedId'] as String,
        ),
        childCtx,
      ),
    ),
    FastChildControlKind.listBox => keyedControl(
      childKey,
      renderListBoxView(
        ListBoxViewNode(
          key: childKey,
          selectedId: propsMap['selectedId'] as String?,
        ),
        childCtx,
      ),
    ),
    FastChildControlKind.searchBox => keyedControl(
      childKey,
      renderSearchBoxView(
        SearchBoxViewNode(
          key: childKey,
          query: (propsMap['value'] as String?) ?? '',
        ),
        childCtx,
      ),
    ),
    FastChildControlKind.slider => keyedControl(
      childKey,
      renderSliderView(
        SliderViewNode(
          key: childKey,
          value: (propsMap['value'] as num).toDouble(),
        ),
        childCtx,
      ),
    ),
    FastChildControlKind.form => keyedControl(
      childKey,
      renderFormView(FormViewNode(key: childKey, values: const []), childCtx),
    ),
  };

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
