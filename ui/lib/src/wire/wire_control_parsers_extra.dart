part of 'wire_control_parsers.dart';

enum FastChildControlKind {
  button,
  checkBox,
  toggleSwitch,
  tabStrip,
  comboBox,
  listBox,
  searchBox,
  slider,
  form,
}

bool isChildNeuronRefKind(String refKind) =>
    refKind.trim().toLowerCase() == 'child';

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

bool isContainerSurfaceFillable(String surfaceKind) =>
    switch (parseSurfaceVariant(surfaceKind).kind) {
      SurfaceVariantKind.recessed ||
      SurfaceVariantKind.elevated ||
      SurfaceVariantKind.acrylic ||
      SurfaceVariantKind.studioFrame ||
      SurfaceVariantKind.generic => true,
      _ => false,
    };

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

enum WireApprovalState { pending, approved, rejected, error }

WireApprovalState parseWireApprovalState(String status) =>
    switch (status.trim().toLowerCase()) {
      'approved' => WireApprovalState.approved,
      'rejected' || 'denied' => WireApprovalState.rejected,
      'error' => WireApprovalState.error,
      _ => WireApprovalState.pending,
    };

enum WireChartKind { columns, line, area, pie }

WireChartKind parseWireChartKind(String kind) =>
    switch (kind.trim().toLowerCase()) {
      'line' => WireChartKind.line,
      'area' => WireChartKind.area,
      'pie' => WireChartKind.pie,
      _ => WireChartKind.columns,
    };

DiffChangeVariant parseWireDiffChangeVariant(String changeKind) =>
    switch (changeKind.trim().toLowerCase()) {
      'added' || 'add' || 'a' || 'new' => DiffChangeVariant.added,
      'deleted' || 'delete' || 'removed' || 'd' => DiffChangeVariant.deleted,
      'renamed' || 'rename' || 'r' => DiffChangeVariant.renamed,
      _ => DiffChangeVariant.modified,
    };

enum WireDraftChannel { email, slack, sms }

WireDraftChannel parseWireDraftChannel(String channel) =>
    switch (channel.trim().toLowerCase()) {
      'slack' => WireDraftChannel.slack,
      'sms' => WireDraftChannel.sms,
      _ => WireDraftChannel.email,
    };

enum WireDraftState { pending, sending, sent, scheduled, discarded, error }

WireDraftState parseWireDraftState(String status) =>
    switch (status.trim().toLowerCase()) {
      'sending' => WireDraftState.sending,
      'sent' => WireDraftState.sent,
      'scheduled' => WireDraftState.scheduled,
      'discarded' => WireDraftState.discarded,
      'error' => WireDraftState.error,
      _ => WireDraftState.pending,
    };

enum WireJobStepStatus { waiting, running, done, failed }

WireJobStepStatus parseWireJobStepStatus(String status) =>
    switch (status.trim().toLowerCase()) {
      'running' => WireJobStepStatus.running,
      'done' => WireJobStepStatus.done,
      'failed' || 'error' => WireJobStepStatus.failed,
      _ => WireJobStepStatus.waiting,
    };

enum WireJobState { running, done, cancelled, error }

WireJobState parseWireJobState(String status) =>
    switch (status.trim().toLowerCase()) {
      'done' => WireJobState.done,
      'cancelled' => WireJobState.cancelled,
      'error' || 'failed' => WireJobState.error,
      _ => WireJobState.running,
    };

enum WireSecretState { pending, entering, saved, skipped }

WireSecretState parseWireSecretState(String status) =>
    switch (status.trim().toLowerCase()) {
      'entering' => WireSecretState.entering,
      'saved' => WireSecretState.saved,
      'skipped' => WireSecretState.skipped,
      _ => WireSecretState.pending,
    };

enum WireActionRowGap { xs, sm, md }

WireActionRowGap parseActionRowGap(String raw) =>
    switch (raw.trim().toLowerCase()) {
      'xs' => WireActionRowGap.xs,
      'md' || 'lg' => WireActionRowGap.md,
      _ => WireActionRowGap.sm,
    };

enum WireActionRowAlignment { start, end, spaceBetween }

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
  if (normalizedSignal == 'gallery.setdensity') {
    if (args is Map) {
      final raw = args['density'] ?? args['Density'];
      if (raw is String && raw.trim().isNotEmpty) {
        return UiDensity.fromId(raw);
      }
    }
    return null;
  }
  if (normalizedSignal == 'settings.set-appearance') {
    if (args is Map) {
      final key = '${args['key'] ?? args['Key'] ?? ''}'.trim().toLowerCase();
      final val = args['value'] ?? args['Value'];
      if (key == 'density' && val is String && val.trim().isNotEmpty) {
        return UiDensity.fromId(val);
      }
    }
  }
  return null;
}
