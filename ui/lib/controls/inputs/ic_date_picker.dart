import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

const _months = [
  'January',
  'February',
  'March',
  'April',
  'May',
  'June',
  'July',
  'August',
  'September',
  'October',
  'November',
  'December',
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
    this.now,
  });

  final String? label;
  final String? valueIso;
  final List<String> presets;
  final ValueChanged<String>? onSelected;
  final DateTime? now;

  @override
  State<IcDatePicker> createState() => _IcDatePickerState();
}

final class _IcDatePickerState extends State<IcDatePicker> {
  late DateTime _month =
      _parse(widget.valueIso) ?? widget.now ?? DateTime.now();

  DateTime? _parse(String? iso) =>
      iso == null || iso.isEmpty ? null : DateTime.tryParse(iso);

  void _pickPreset(String preset) {
    final base = widget.now ?? DateTime.now();
    final target = switch (preset.toLowerCase()) {
      'tomorrow' => base.add(const Duration(days: 1)),
      'next week' => base.add(const Duration(days: 7)),
      _ => base,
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

    Widget navBtn(String icon, VoidCallback onTap) => NakedButton(
      onPressed: onTap,
      builder: (_, state, _) => Container(
        width: 22,
        height: 22,
        alignment: Alignment.center,
        decoration: BoxDecoration(
          color: state.isHovered
              ? t.colors.overlayHover
              : const Color(0x00000000),
          shape: BoxShape.circle,
          boxShadow: state.isFocused ? t.focusRing : const [],
        ),
        child: IcIcon(
          name: icon,
          size: 13,
          color: state.isHovered ? t.colors.ink : t.colors.inkMuted,
        ),
      ),
    );

    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.start,
      spacing: t.space.p6,
      children: [
        if (widget.label != null && widget.label!.isNotEmpty)
          Text(
            widget.label!,
            style: t.type.caption.copyWith(color: t.colors.ink),
          ),
        Container(
          width: 256,
          padding: EdgeInsets.all(t.space.p12),
          decoration: BoxDecoration(
            color: t.colors.recessed,
            borderRadius: BorderRadius.circular(t.radii.button),
            border: Border.all(color: t.colors.border),
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            spacing: t.space.p6,
            children: [
              Row(
                children: [
                  Expanded(
                    child: Text(
                      '${_months[_month.month - 1]} ${_month.year}',
                      style: t.type.bodyStrong.copyWith(fontSize: 12),
                    ),
                  ),
                  navBtn(
                    'caret-left',
                    () => setState(
                      () => _month = DateTime(_month.year, _month.month - 1),
                    ),
                  ),
                  navBtn(
                    'caret-right',
                    () => setState(
                      () => _month = DateTime(_month.year, _month.month + 1),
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
                        style: t.type.keyCap.copyWith(
                          fontWeight: FontWeight.w400,
                          color: t.colors.inkMuted,
                        ),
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
                              return const SizedBox(height: 26);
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
                                height: 26,
                                alignment: Alignment.center,
                                decoration: BoxDecoration(
                                  color: isSel
                                      ? t.colors.accent
                                      : state.isHovered
                                      ? t.colors.overlayHover
                                      : const Color(0x00000000),
                                  borderRadius: BorderRadius.circular(
                                    t.radii.sm,
                                  ),
                                  boxShadow: state.isFocused
                                      ? t.focusRing
                                      : const [],
                                ),
                                child: Text(
                                  '$day',
                                  style: t.type.codeInline.copyWith(
                                    fontSize: 11,
                                    color: isSel
                                        ? t.colors.contrastWell
                                        : t.colors.inkSecondary,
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
                  spacing: t.space.p8,
                  runSpacing: t.space.p4,
                  children: [
                    for (final preset in widget.presets)
                      NakedButton(
                        onPressed: () => _pickPreset(preset),
                        builder: (_, state, _) => Text(
                          preset,
                          style: t.type.keyCap.copyWith(
                            fontWeight: FontWeight.w400,
                            color: state.isHovered
                                ? t.colors.accent
                                : t.colors.inkMuted,
                          ),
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
