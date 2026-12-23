import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:mix/mix.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_shadows.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';

part 'style_mapper.dart';

enum UiMotionPreset {
  instant(Duration.zero, Curves.linear),
  snappy(Duration(milliseconds: 110), Curves.easeOutCubic),
  standard(Duration(milliseconds: 180), Curves.easeOutCubic),
  expressive(Duration(milliseconds: 280), Curves.easeInOutCubicEmphasized),
  spring(Duration(milliseconds: 220), Curves.easeOutBack);

  const UiMotionPreset(this.duration, this.curve);
  final Duration duration;
  final Curve curve;
}

double? _nonNegativeDouble(Object? raw) {
  if (raw is! num) return null;
  final v = raw.toDouble();
  if (!v.isFinite) return null;
  return math.max(0.0, v);
}

@immutable
final class UiStyleStateOverride {
  const UiStyleStateOverride({
    this.tone,
    this.typography,
    this.elevation,
    this.icon,
    this.motion,
    this.paddingX,
    this.paddingY,
    this.gap,
    this.radius,
    this.scale,
  });

  final String? tone;
  final String? typography;
  final String? elevation;
  final String? icon;
  final UiMotionPreset? motion;
  final double? paddingX;
  final double? paddingY;
  final double? gap;
  final double? radius;
  final double? scale;

  static UiStyleStateOverride? fromJson(Object? raw) {
    if (raw is! Map) return null;
    return UiStyleStateOverride(
      tone: raw['tone'] != null ? '${raw['tone']}'.trim().toLowerCase() : null,
      typography: raw['typography'] != null
          ? '${raw['typography']}'.trim().toLowerCase()
          : null,
      elevation: raw['elevation'] != null
          ? '${raw['elevation']}'.trim().toLowerCase()
          : null,
      icon: raw['icon'] as String?,
      motion: UiStyleData._parseMotionNullable(raw['motion']),
      paddingX: _nonNegativeDouble(raw['paddingX'] ?? raw['px']),
      paddingY: _nonNegativeDouble(raw['paddingY'] ?? raw['py']),
      gap: _nonNegativeDouble(raw['gap']),
      radius: _nonNegativeDouble(raw['radius']),
      scale: (raw['scale'] as num?)?.toDouble(),
    );
  }

  @override
  bool operator ==(Object other) =>
      other is UiStyleStateOverride &&
      other.tone == tone &&
      other.typography == typography &&
      other.elevation == elevation &&
      other.icon == icon &&
      other.motion == motion &&
      other.paddingX == paddingX &&
      other.paddingY == paddingY &&
      other.gap == gap &&
      other.radius == radius &&
      other.scale == scale;

  @override
  int get hashCode => Object.hash(
    tone,
    typography,
    elevation,
    icon,
    motion,
    paddingX,
    paddingY,
    gap,
    radius,
    scale,
  );
}

@immutable
final class UiStyleData {
  const UiStyleData({
    this.tone = 'default',
    this.typography = 'body',
    this.elevation = 'flat',
    this.icon,
    this.motion = UiMotionPreset.standard,
    this.paddingX,
    this.paddingY,
    this.gap,
    this.radius,
    this.scale,
    this.hover,
    this.press,
    this.focus,
  });

  final String tone;
  final String typography;
  final String elevation;
  final String? icon;
  final UiMotionPreset motion;
  final double? paddingX;
  final double? paddingY;
  final double? gap;
  final double? radius;
  final double? scale;
  final UiStyleStateOverride? hover;
  final UiStyleStateOverride? press;
  final UiStyleStateOverride? focus;

  bool get hasCustomTone => tone != 'default';
  bool get hasCustomElevation => elevation != 'flat';

  factory UiStyleData.fromJson(Map<String, dynamic>? json) {
    if (json == null) return const UiStyleData();
    final rawTone =
        json['tone'] ?? _presetToTone(json['variant'] ?? json['preset']);
    return UiStyleData(
      tone: '${rawTone ?? 'default'}'.trim().toLowerCase(),
      typography: '${json['typography'] ?? 'body'}'.trim().toLowerCase(),
      elevation: '${json['elevation'] ?? 'flat'}'.trim().toLowerCase(),
      icon: json['icon'] as String?,
      motion: _parseMotion(json['motion']),
      paddingX: _nonNegativeDouble(json['paddingX'] ?? json['px']),
      paddingY: _nonNegativeDouble(json['paddingY'] ?? json['py']),
      gap: _nonNegativeDouble(json['gap']),
      radius: _nonNegativeDouble(json['radius']),
      scale: (json['scale'] as num?)?.toDouble(),
      hover: UiStyleStateOverride.fromJson(json['hover']),
      press: UiStyleStateOverride.fromJson(json['press']),
      focus: UiStyleStateOverride.fromJson(json['focus']),
    );
  }

  static UiStyleData? fromWire(Object? raw) {
    if (raw is Map<String, dynamic>) {
      return UiStyleData.fromJson(raw);
    }
    if (raw is Map) {
      return UiStyleData.fromJson(
        raw.map((key, value) => MapEntry('$key', value)),
      );
    }
    if (raw is String && raw.trim().isNotEmpty) {
      return UiStyleData.fromPreset(raw);
    }
    return null;
  }

  factory UiStyleData.fromPreset(String preset) {
    final normalized = preset.trim().toLowerCase();
    return switch (normalized) {
      'primary' => const UiStyleData(
        tone: 'accent',
        hover: UiStyleStateOverride(tone: 'accentstrong'),
      ),
      'ghost' => const UiStyleData(
        tone: 'ghost',
        hover: UiStyleStateOverride(tone: 'subtle'),
      ),
      'danger' => const UiStyleData(tone: 'danger'),
      'link' => const UiStyleData(tone: 'link'),
      'secondary' || '' => const UiStyleData(
        tone: 'secondary',
        hover: UiStyleStateOverride(tone: 'subtle'),
      ),
      _ => UiStyleData(tone: normalized),
    };
  }

  UiStyleData resolve({
    bool hovered = false,
    bool pressed = false,
    bool focused = false,
  }) {
    final focusOv = focused ? focus : null;
    final hoverOv = hovered ? hover : null;
    final pressOv = pressed ? press : null;
    if (focusOv == null && hoverOv == null && pressOv == null) return this;

    return UiStyleData(
      tone: pressOv?.tone ?? hoverOv?.tone ?? focusOv?.tone ?? tone,
      typography:
          pressOv?.typography ??
          hoverOv?.typography ??
          focusOv?.typography ??
          typography,
      elevation:
          pressOv?.elevation ??
          hoverOv?.elevation ??
          focusOv?.elevation ??
          elevation,
      icon: pressOv?.icon ?? hoverOv?.icon ?? focusOv?.icon ?? icon,
      motion: pressOv?.motion ?? hoverOv?.motion ?? focusOv?.motion ?? motion,
      paddingX:
          pressOv?.paddingX ??
          hoverOv?.paddingX ??
          focusOv?.paddingX ??
          paddingX,
      paddingY:
          pressOv?.paddingY ??
          hoverOv?.paddingY ??
          focusOv?.paddingY ??
          paddingY,
      gap: pressOv?.gap ?? hoverOv?.gap ?? focusOv?.gap ?? gap,
      radius: pressOv?.radius ?? hoverOv?.radius ?? focusOv?.radius ?? radius,
      scale: pressOv?.scale ?? hoverOv?.scale ?? focusOv?.scale ?? scale,
      hover: hover,
      press: press,
      focus: focus,
    );
  }

  static String? _presetToTone(Object? raw) {
    if (raw is! String || raw.trim().isEmpty) return null;
    return switch (raw.trim().toLowerCase()) {
      'primary' => 'accent',
      'secondary' => 'secondary',
      'ghost' => 'ghost',
      'danger' => 'danger',
      'link' => 'link',
      final other => other,
    };
  }

  static UiMotionPreset _parseMotion(Object? raw) =>
      _parseMotionNullable(raw) ?? UiMotionPreset.standard;

  static UiMotionPreset? _parseMotionNullable(Object? raw) {
    if (raw == null) return null;
    final name = '$raw'.trim().toLowerCase();
    for (final preset in UiMotionPreset.values) {
      if (preset.name == name) return preset;
    }
    return null;
  }

  @override
  bool operator ==(Object other) =>
      other is UiStyleData &&
      other.tone == tone &&
      other.typography == typography &&
      other.elevation == elevation &&
      other.icon == icon &&
      other.motion == motion &&
      other.paddingX == paddingX &&
      other.paddingY == paddingY &&
      other.gap == gap &&
      other.radius == radius &&
      other.scale == scale &&
      other.hover == hover &&
      other.press == press &&
      other.focus == focus;

  @override
  int get hashCode => Object.hash(
    tone,
    typography,
    elevation,
    icon,
    motion,
    paddingX,
    paddingY,
    gap,
    radius,
    scale,
    hover,
    press,
    focus,
  );
}
