part of 'view_host.dart';

extension _ViewHostLifecycleExtension on _ViewHostState {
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
        _applyState(() {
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
        _applyState(() {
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
}

bool _isTransientChildLoadError(Object error) {
  if (error is TimeoutException) return true;
  if (error is UiRequestException) {
    return error.statusCode == 409 ||
        error.statusCode == 503 ||
        error.statusCode == 408;
  }
  return false;
}
