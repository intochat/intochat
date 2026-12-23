part of 'node_parsers.dart';

WireViewTransition parseViewTransition(String raw) =>
    switch (raw.trim().toLowerCase()) {
      'fade-through' || 'fadethrough' => WireViewTransition.fadeThrough,
      'shared-axis-x' || 'sharedaxisx' => WireViewTransition.sharedAxisX,
      'shared-axis-z' || 'sharedaxisz' => WireViewTransition.sharedAxisZ,
      'camera-fly-to' || 'cameraflyto' => WireViewTransition.cameraFlyTo,
      'hero-morph' || 'heromorph' => WireViewTransition.heroMorph,
      _ => WireViewTransition.none,
    };

bool isFillingNeuronRefKind(String refKind, {String? neuronType}) {
  final kind = refKind.trim().toLowerCase();
  if (kind == 'viewport' || kind == 'webbrowser') return true;
  if (kind == 'child') {
    final type = neuronType?.trim();
    if (type == null || type.isEmpty) return true;
    return switch (type) {
      'control.chatThread' ||
      'control.canvas' ||
      'control.queryTable' ||
      'control.kanban' ||
      'control.codeDiff' => true,
      _ => false,
    };
  }
  return false;
}

FastChildControlKind? parseFastChildControlKind(
  String? neuronType,
  Map<String, dynamic> propsMap,
) {
  final t = neuronType?.trim() ?? '';
  if (t.isEmpty || propsMap.isEmpty) return null;
  return switch (t) {
    'control.button' => FastChildControlKind.button,
    'control.checkBox' when propsMap['isOn'] is bool =>
      FastChildControlKind.checkBox,
    'control.toggleSwitch' when propsMap['isOn'] is bool =>
      FastChildControlKind.toggleSwitch,
    'control.tabStrip' when propsMap['selectedId'] is String =>
      FastChildControlKind.tabStrip,
    'control.comboBox' when propsMap['selectedId'] is String =>
      FastChildControlKind.comboBox,
    'control.listBox'
        when propsMap['selectedId'] is String ||
            propsMap['selectionMode'] == 'None' ||
            propsMap['onSelect'] != null =>
      FastChildControlKind.listBox,
    'control.searchBox'
        when propsMap['value'] is String || propsMap['onSearch'] != null =>
      FastChildControlKind.searchBox,
    'control.slider' when propsMap['value'] is num =>
      FastChildControlKind.slider,
    'control.form'
        when propsMap['fields'] is List &&
            (propsMap['fields'] as List).isNotEmpty =>
      FastChildControlKind.form,
    _ => null,
  };
}

String shellBodyTransitionSignature(Node body, String transition) {
  String describe(Node n, int depth) {
    if (depth > 2) return n.kind;
    return switch (n) {
      BrainSceneNode(:final selectedId, :final zoomTargetId) =>
        'brain:${selectedId ?? ''}:${zoomTargetId ?? ''}',
      WebBrowserNode(:final key, :final url) => 'browser:$key:$url',
      NeuronRefNode(:final refKind, :final neuronUri) =>
        'ref:$refKind:$neuronUri',
      SplitPaneNode(:final leading, :final trailing) =>
        'split:${describe(leading, depth + 1)}|${describe(trailing, depth + 1)}',
      ColumnNode(:final children) =>
        'col:${children.length}:${children.isEmpty ? '' : describe(children.first, depth + 1)}:${children.length < 2 ? '' : describe(children.last, depth + 1)}',
      SurfaceNode(:final surfaceKind, :final title, :final children) =>
        'surf:$surfaceKind:${title ?? ''}:${children.isEmpty ? '' : describe(children.first, depth + 1)}',
      CardNode(:final title, :final children) =>
        'card:$title:${children.isEmpty ? '' : describe(children.first, depth + 1)}',
      _ => n.kind,
    };
  }

  return '${parseViewTransition(transition).name}:${describe(body, 0)}';
}

WireActionRowGap parseActionRowGap(String raw) =>
    switch (raw.trim().toLowerCase()) {
      'xs' => WireActionRowGap.xs,
      'md' || 'lg' => WireActionRowGap.md,
      _ => WireActionRowGap.sm,
    };

WireActionRowAlignment parseActionRowAlignment(String raw) =>
    switch (raw.trim().toLowerCase()) {
      'end' => WireActionRowAlignment.end,
      'space-between' || 'spacebetween' => WireActionRowAlignment.spaceBetween,
      _ => WireActionRowAlignment.start,
    };

bool isDangerButtonWire(String tone, Object? style, ButtonVariant? variant) {
  if (variant == ButtonVariant.dangerPrimary ||
      variant == ButtonVariant.dangerSecondary) {
    return true;
  }
  final t = tone.trim().toLowerCase();
  if (t == 'error' || t == 'danger') return true;
  if (style is String) {
    final s = style.trim().toLowerCase();
    return s == 'danger' || s == 'dangerprimary';
  }
  if (style is Map) {
    final st = '${style['tone'] ?? ''}'.trim().toLowerCase();
    return st == 'error' || st == 'danger';
  }
  return false;
}

UiDensity? parseDensityChangeCommand(String signal, Object? args) {
  final normalizedSignal = signal.trim().toLowerCase();
  if (normalizedSignal == 'gallery.setdensity' && args is Map) {
    final raw = args['density'] ?? args['Density'];
    if (raw is String && raw.trim().isNotEmpty) return UiDensity.fromId(raw);
    return null;
  }
  if (normalizedSignal == 'settings.set-appearance' && args is Map) {
    final key = '${args['key'] ?? args['Key'] ?? ''}'.trim().toLowerCase();
    final val = args['value'] ?? args['Value'];
    if (key == 'density' && val is String && val.trim().isNotEmpty) {
      return UiDensity.fromId(val);
    }
  }
  return null;
}
