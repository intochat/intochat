import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

const _months = [
  'Jan',
  'Feb',
  'Mar',
  'Apr',
  'May',
  'Jun',
  'Jul',
  'Aug',
  'Sep',
  'Oct',
  'Nov',
  'Dec',
];
const _weekdays = ['Mo', 'Tu', 'We', 'Th', 'Fr', 'Sa', 'Su'];

String _isoDate(DateTime d) =>
    '${d.year.toString().padLeft(4, '0')}-${d.month.toString().padLeft(2, '0')}-${d.day.toString().padLeft(2, '0')}';

final class IcDatePicker extends StatefulWidget {
  const IcDatePicker({
    super.key,
    this.label,
    this.valueIso,
    this.presets = const ['Today', 'Tomorrow', 'Next Week'],
    this.onSelected,
  });

  final String? label;
  final String? valueIso;
  final List<String> presets;
  final ValueChanged<String>? onSelected;

  @override
  State<IcDatePicker> createState() => _IcDatePickerState();
}

final class _IcDatePickerState extends State<IcDatePicker> {
  late DateTime _month = _parse(widget.valueIso) ?? DateTime.now();

  DateTime? _parse(String? iso) =>
      iso == null || iso.isEmpty ? null : DateTime.tryParse(iso);

  void _pickPreset(String preset) {
    final now = DateTime.now();
    final target = switch (preset.toLowerCase()) {
      'tomorrow' => now.add(const Duration(days: 1)),
      'next week' => now.add(const Duration(days: 7)),
      _ => now,
    };
    setState(() => _month = DateTime(target.year, target.month));
    widget.onSelected?.call(_isoDate(target));
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final selected = _parse(widget.valueIso);
    final firstDay = DateTime(_month.year, _month.month, 1);
    final daysInMonth = DateTime(_month.year, _month.month + 1, 0).day;
    final leadingBlanks = firstDay.weekday - 1;
    final totalCells = leadingBlanks + daysInMonth;
    final rows = (totalCells / 7).ceil();

    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.start,
      spacing: t.space.p6,
      children: [
        if (widget.label != null && widget.label!.isNotEmpty)
          Text(widget.label!, style: t.type.caption.copyWith(color: t.colors.ink)),
        Container(
          width: 264,
          padding: EdgeInsets.all(t.space.p12),
          decoration: BoxDecoration(
            color: t.colors.surface,
            borderRadius: BorderRadius.circular(t.radii.card),
            border: Border.all(color: t.colors.border),
            boxShadow: t.elevation.md,
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            spacing: t.space.p8,
            children: [
              Row(
                children: [
                  NakedButton(
                    onPressed: () => setState(
                      () => _month = DateTime(_month.year, _month.month - 1),
                    ),
                    builder: (_, _, _) => IcIcon(
                      name: 'caret-left',
                      size: 14,
                      color: t.colors.inkMuted,
                    ),
                  ),
                  Expanded(
                    child: Text(
                      '${_months[_month.month - 1]} ${_month.year}',
                      textAlign: TextAlign.center,
                      style: t.type.controlLabel,
                    ),
                  ),
                  NakedButton(
                    onPressed: () => setState(
                      () => _month = DateTime(_month.year, _month.month + 1),
                    ),
                    builder: (_, _, _) => IcIcon(
                      name: 'caret-right',
                      size: 14,
                      color: t.colors.inkMuted,
                    ),
                  ),
                ],
              ),
              Row(
                children: [
                  for (final w in _weekdays)
                    Expanded(
                      child: Text(
                        w,
                        textAlign: TextAlign.center,
                        style: t.type.caption,
                      ),
                    ),
                ],
              ),
              for (var r = 0; r < rows; r++)
                Row(
                  children: [
                    for (var c = 0; c < 7; c++)
                      Expanded(
                        child: Builder(
                          builder: (_) {
                            final day = r * 7 + c - leadingBlanks + 1;
                            if (day < 1 || day > daysInMonth) {
                              return const SizedBox(height: 28);
                            }
                            final dt = DateTime(_month.year, _month.month, day);
                            final isSel =
                                selected != null &&
                                selected.year == dt.year &&
                                selected.month == dt.month &&
                                selected.day == dt.day;
                            return NakedButton(
                              onPressed: () =>
                                  widget.onSelected?.call(_isoDate(dt)),
                              builder: (_, state, _) => Container(
                                height: 28,
                                alignment: Alignment.center,
                                decoration: BoxDecoration(
                                  color: isSel
                                      ? t.colors.accent
                                      : state.isHovered
                                      ? t.colors.recessed
                                      : const Color(0x00000000),
                                  borderRadius: BorderRadius.circular(
                                    t.radii.pill,
                                  ),
                                ),
                                child: Text(
                                  '$day',
                                  style: t.type.caption.copyWith(
                                    color: isSel
                                        ? t.colors.onAccent
                                        : t.colors.ink,
                                  ),
                                ),
                              ),
                            );
                          },
                        ),
                      ),
                  ],
                ),
              if (widget.presets.isNotEmpty)
                Wrap(
                  spacing: t.space.p6,
                  runSpacing: t.space.p4,
                  children: [
                    for (final preset in widget.presets)
                      NakedButton(
                        onPressed: () => _pickPreset(preset),
                        builder: (_, state, _) => Container(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 8,
                            vertical: 3,
                          ),
                          decoration: BoxDecoration(
                            color: state.isHovered
                                ? t.colors.accentSoft
                                : t.colors.recessed,
                            borderRadius: BorderRadius.circular(t.radii.pill),
                            border: Border.all(color: t.colors.border),
                          ),
                          child: Text(preset, style: t.type.caption),
                        ),
                      ),
                  ],
                ),
            ],
          ),
        ),
      ],
    );
  }
}

final class IcTimePicker extends StatelessWidget {
  const IcTimePicker({
    super.key,
    this.label,
    this.value,
    this.presets = const ['09:00', '12:00', '15:00', '18:00'],
    this.onSelected,
  });

  final String? label;
  final String? value;
  final List<String> presets;
  final ValueChanged<String>? onSelected;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.start,
      spacing: t.space.p6,
      children: [
        if (label != null && label!.isNotEmpty)
          Text(label!, style: t.type.caption.copyWith(color: t.colors.ink)),
        Container(
          padding: EdgeInsets.all(t.space.p12),
          decoration: BoxDecoration(
            color: t.colors.surface,
            borderRadius: BorderRadius.circular(t.radii.card),
            border: Border.all(color: t.colors.border),
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            spacing: t.space.p8,
            children: [
              Row(
                mainAxisSize: MainAxisSize.min,
                spacing: t.space.p8,
                children: [
                  IcIcon(name: 'clock', size: 15, color: t.colors.accent),
                  Text(
                    value ?? '--:--',
                    style: t.type.codeInline.copyWith(color: t.colors.accent),
                  ),
                ],
              ),
              Wrap(
                spacing: t.space.p6,
                runSpacing: t.space.p6,
                children: [
                  for (final slot in presets)
                    NakedButton(
                      onPressed: onSelected != null
                          ? () => onSelected!(slot)
                          : null,
                      builder: (_, state, _) {
                        final selected = slot == value;
                        return Container(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 8,
                            vertical: 4,
                          ),
                          decoration: BoxDecoration(
                            color: selected
                                ? t.colors.accentSoft
                                : t.colors.recessed,
                            borderRadius: BorderRadius.circular(t.radii.pill),
                            border: Border.all(
                              color: selected
                                  ? t.colors.accent
                                  : t.colors.border,
                            ),
                            boxShadow: state.isFocused ? t.focusRing : const [],
                          ),
                          child: Text(
                            slot,
                            style: t.type.codeInline.copyWith(
                              color: selected ? t.colors.accent : t.colors.ink,
                            ),
                          ),
                        );
                      },
                    ),
                ],
              ),
            ],
          ),
        ),
      ],
    );
  }
}

Color _hexToColor(String hex, Color fallback) {
  final clean = hex.trim().replaceFirst('#', '');
  if (clean.length == 6) {
    final v = int.tryParse('FF$clean', radix: 16);
    if (v != null) return Color(v);
  }
  return fallback;
}

final class IcColorPicker extends StatelessWidget {
  const IcColorPicker({
    super.key,
    this.label,
    this.valueHex,
    this.swatches = const [
      '#C85A32',
      '#2E6F40',
      '#2563EB',
      '#7C3AED',
      '#D97706',
      '#DC2626',
    ],
    this.opacityPercent = 100,
    this.onSelected,
  });

  final String? label;
  final String? valueHex;
  final List<String> swatches;
  final int opacityPercent;
  final ValueChanged<String>? onSelected;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final activeHex = (valueHex ?? swatches.firstOrNull ?? '#C85A32')
        .toUpperCase();
    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.start,
      spacing: t.space.p6,
      children: [
        if (label != null && label!.isNotEmpty)
          Text(label!, style: t.type.caption.copyWith(color: t.colors.ink)),
        Container(
          padding: EdgeInsets.all(t.space.p12),
          decoration: BoxDecoration(
            color: t.colors.surface,
            borderRadius: BorderRadius.circular(t.radii.card),
            border: Border.all(color: t.colors.border),
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            spacing: t.space.p10,
            children: [
              Wrap(
                spacing: t.space.p8,
                runSpacing: t.space.p8,
                children: [
                  for (final hex in swatches)
                    NakedButton(
                      onPressed: onSelected != null
                          ? () => onSelected!(hex)
                          : null,
                      builder: (_, state, _) {
                        final selected = hex.toUpperCase() == activeHex;
                        final color = _hexToColor(hex, t.colors.accent);
                        return Container(
                          width: 24,
                          height: 24,
                          padding: const EdgeInsets.all(2),
                          decoration: BoxDecoration(
                            shape: BoxShape.circle,
                            border: Border.all(
                              color: selected
                                  ? t.colors.ink
                                  : const Color(0x00000000),
                              width: 1.5,
                            ),
                            boxShadow: state.isFocused ? t.focusRing : const [],
                          ),
                          child: DecoratedBox(
                            decoration: BoxDecoration(
                              color: color,
                              shape: BoxShape.circle,
                            ),
                          ),
                        );
                      },
                    ),
                ],
              ),
              Row(
                mainAxisSize: MainAxisSize.min,
                spacing: t.space.p10,
                children: [
                  Text(activeHex, style: t.type.codeInline),
                  Text(
                    '$opacityPercent%',
                    style: t.type.codeInline.copyWith(color: t.colors.inkMuted),
                  ),
                ],
              ),
            ],
          ),
        ),
      ],
    );
  }
}
