import 'package:flutter/material.dart';

/// The accent choices Settings and the shell share. `default` follows the active style preset.
const List<({String id, String label, Color? color})> uiAccentChoices = [
  (id: 'default', label: 'Default', color: null),
  (id: 'cobalt', label: 'Cobalt', color: Color(0xFF1F5EFF)),
  (id: 'fluent-blue', label: 'Fluent Blue', color: Color(0xFF0078D4)),
  (id: 'terracotta', label: 'Terracotta', color: Color(0xFFC96442)),
  (id: 'emerald', label: 'Emerald', color: Color(0xFF10B981)),
  (id: 'teal', label: 'Teal', color: Color(0xFF0D9488)),
  (id: 'amber', label: 'Amber', color: Color(0xFFD97706)),
  (id: 'crimson', label: 'Crimson', color: Color(0xFFE11D48)),
  (id: 'sage', label: 'Sage', color: Color(0xFF3D7A5A)),
];

Color? uiAccentColor(String? id) {
  if (id == null || id.isEmpty || id == 'default') return null;
  for (final choice in uiAccentChoices) {
    if (choice.id == id) return choice.color;
  }
  return null;
}

T uiEnumOr<T extends Enum>(List<T> values, String? id, T fallback) {
  if (id == null || id.isEmpty) return fallback;
  for (final value in values) {
    if (value.name == id) return value;
  }
  return fallback;
}
