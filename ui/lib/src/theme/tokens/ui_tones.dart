library;

enum UiDensity {
  compact(0.82, 'compact', 'Compact'),
  comfortable(1.0, 'comfortable', 'Comfortable'),
  spacious(1.18, 'spacious', 'Spacious');

  const UiDensity(this.factor, this.id, this.label);

  final double factor;
  final String id;
  final String label;

  static UiDensity fromId(String? raw) =>
      values.asNameMap()[raw?.trim().toLowerCase()] ?? UiDensity.comfortable;
}

enum UiNodeTone { neutral, accent, done, working, error }

enum TextToneVariant { muted, strong, semantic }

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
