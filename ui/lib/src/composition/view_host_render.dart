part of 'view_host.dart';

const _viewHostReferable = {'viewport', 'webbrowser'};

extension _ViewHostRenderExtension on _ViewHostState {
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

  Widget? _buildReference(
    String rawKind,
    String rawName,
    String identity,
    Set<String> activeChildAncestors,
    Map<String, dynamic> props,
  ) {
    final kind = rawKind.trim().toLowerCase();
    if (kind == 'confirmation') return null;

    if (_viewHostReferable.contains(kind)) {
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
}
