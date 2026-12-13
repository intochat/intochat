/// Semantic node tones and pure wire tone/style/density parsers.
library;

/// Spatial density scale for spacing, row heights, paddings, and control heights.
enum UiDensity {
  compact(0.82, 'compact', 'Compact'),
  comfortable(1.0, 'comfortable', 'Comfortable'),
  spacious(1.18, 'spacious', 'Spacious');

  const UiDensity(this.factor, this.id, this.label);

  /// Multiplier applied to general spacing tokens.
  final double factor;

  /// Canonical persisted wire identifier (`compact`, `comfortable`, `spacious`).
  final String id;

  /// Human-readable display label.
  final String label;

  /// Resolves a stored density identifier, defaulting to [UiDensity.comfortable].
  static UiDensity fromId(String? raw) {
    final normalized = raw?.trim().toLowerCase();
    for (final value in values) {
      if (value.id == normalized) return value;
    }
    return UiDensity.comfortable;
  }
}

/// Semantic node tone resolved across `Badge`, `TagPill`, `Text`, and `InfoBar`.
enum UiNodeTone { neutral, accent, done, working, error }

enum TextToneVariant { muted, strong, semantic }

/// Resolves all C# semantic tone strings (`accent`, `ok`, `info`, `warn`, `needs-you`, `idle`, etc.).
UiNodeTone nodeToneOf(String tone) => parseUiNodeTone(tone);

UiNodeTone parseUiNodeTone(String tone) => switch (tone.trim().toLowerCase()) {
  'accent' ||
  'primary' ||
  'info' ||
  'needs-you' ||
  'needs_you' ||
  'needsyou' => UiNodeTone.accent,
  'done' ||
  'ok' ||
  'success' ||
  'positive' ||
  'connected' ||
  'saved' => UiNodeTone.done,
  'working' ||
  'warn' ||
  'warning' ||
  'pending' ||
  'running' ||
  'syncing' ||
  'saving' => UiNodeTone.working,
  'error' ||
  'danger' ||
  'critical' ||
  'failed' ||
  'destructive' => UiNodeTone.error,
  _ => UiNodeTone.neutral,
};

(TextToneVariant, UiNodeTone) parseTextTone(String raw) {
  final lower = raw.trim().toLowerCase();
  return switch (lower) {
    'muted' ||
    'subtle' ||
    'ghost' => (TextToneVariant.muted, UiNodeTone.neutral),
    'strong' => (TextToneVariant.strong, UiNodeTone.neutral),
    _ => (TextToneVariant.semantic, parseUiNodeTone(lower)),
  };
}

enum WireButtonStyleKind {
  primary,
  secondary,
  soft,
  ghost,
  danger,
  dangerPrimary,
  link,
}

WireButtonStyleKind parseWireButtonStyleKind(String style, String tone) =>
    switch (style.trim().toLowerCase()) {
      'primary' => WireButtonStyleKind.primary,
      'soft' => WireButtonStyleKind.soft,
      'ghost' => WireButtonStyleKind.ghost,
      'danger' ||
      'dangersecondary' ||
      'danger-secondary' => WireButtonStyleKind.danger,
      'dangerprimary' || 'danger-primary' => WireButtonStyleKind.dangerPrimary,
      'link' => WireButtonStyleKind.link,
      _ when parseUiNodeTone(tone) == UiNodeTone.accent =>
        WireButtonStyleKind.primary,
      _ => WireButtonStyleKind.secondary,
    };

enum WireControlSizeKind { sm, md, lg }

WireControlSizeKind? parseWireControlSizeKind(String? raw) =>
    switch (raw?.trim().toLowerCase()) {
      'sm' || 'small' || 'compact' => WireControlSizeKind.sm,
      'md' || 'medium' || 'default' => WireControlSizeKind.md,
      'lg' || 'large' => WireControlSizeKind.lg,
      _ => null,
    };

enum WireInlineSaveState { idle, dirty, saving, saved, invalid }

WireInlineSaveState parseWireInlineSaveState(String raw) =>
    switch (raw.trim().toLowerCase()) {
      'dirty' => WireInlineSaveState.dirty,
      'saving' => WireInlineSaveState.saving,
      'saved' => WireInlineSaveState.saved,
      'invalid' || 'error' => WireInlineSaveState.invalid,
      _ => WireInlineSaveState.idle,
    };
