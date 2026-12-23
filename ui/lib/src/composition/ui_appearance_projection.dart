import 'package:flutter/foundation.dart' show ValueNotifier;

typedef UiAppearance = ({
  String? accent,
  String? radius,
  String? motion,
  String? composerSubmitLabel,
});

const UiAppearance kDefaultUiAppearance = (
  accent: null,
  radius: null,
  motion: null,
  composerSubmitLabel: null,
);

final class UiAppearanceProjection extends ValueNotifier<UiAppearance> {
  UiAppearanceProjection() : super(kDefaultUiAppearance);

  void applySettingsJson(Map<String, dynamic> json) {
    final vars = <String, String>{
      if (json['variables'] case final List<dynamic> raw)
        for (final entry in raw)
          if (entry is Map<dynamic, dynamic> &&
              entry['key'] is String &&
              entry['value'] is String)
            (entry['key'] as String).trim().toLowerCase():
                (entry['value'] as String).trim(),
    };

    String? pick(String? primary, [String? fallback]) {
      final candidate = (primary != null && primary.trim().isNotEmpty)
          ? primary.trim()
          : fallback?.trim();
      return (candidate != null && candidate.isNotEmpty) ? candidate : null;
    }

    value = (
      accent: pick(vars['ui.accent']),
      radius: pick(vars['ui.radius']),
      motion: pick(vars['ui.motion']),
      composerSubmitLabel: pick(
        json['composerSubmitLabel'] as String?,
        vars['ui.composer.submit-label'],
      ),
    );
  }

  void reset() => value = kDefaultUiAppearance;
}
