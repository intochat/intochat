part of '../desktop_overlays.dart';

class _ClockPopover extends StatelessWidget {
  const _ClockPopover();

  static const _weekdays = [
    'Monday',
    'Tuesday',
    'Wednesday',
    'Thursday',
    'Friday',
    'Saturday',
    'Sunday',
  ];

  static const _months = [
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

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final now = DateTime.now();
    final headerText =
        '${_weekdays[now.weekday - 1]}, ${now.day} ${_months[now.month - 1]}';
    final firstOfMonth = DateTime(now.year, now.month, 1);
    final startOffset = firstOfMonth.weekday - 1;
    final daysInMonth = DateUtils.getDaysInMonth(now.year, now.month);
    final cells = <int?>[
      for (var i = 0; i < startOffset; i++) null,
      for (var d = 1; d <= daysInMonth; d++) d,
    ];
    while (cells.length % 7 != 0) {
      cells.add(null);
    }

    return Padding(
      padding: const EdgeInsets.all(6),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        mainAxisSize: MainAxisSize.min,
        children: [
          Text(
            headerText,
            style: UiType.textStyle(
              14,
              weight: FontWeight.w600,
              color: c.textStrong,
            ),
          ),
          const SizedBox(height: 2),
          Text(
            '${_months[now.month - 1]} ${now.year} · DigitalBrain Schedule',
            style: UiType.textStyle(12, color: c.textMuted),
          ),
          const SizedBox(height: 10),
          Row(
            children: [
              for (final d in const ['M', 'T', 'W', 'T', 'F', 'S', 'S'])
                Expanded(
                  child: Center(
                    child: Text(
                      d,
                      style: UiType.textStyle(
                        12,
                        weight: FontWeight.w600,
                        color: c.textSubtle,
                      ),
                    ),
                  ),
                ),
            ],
          ),
          const SizedBox(height: 4),
          for (var r = 0; r < cells.length ~/ 7; r++)
            Padding(
              padding: const EdgeInsets.symmetric(vertical: 2),
              child: Row(
                children: [
                  for (var col = 0; col < 7; col++)
                    Expanded(
                      child: Builder(
                        builder: (_) {
                          final day = cells[r * 7 + col];
                          if (day == null) return const SizedBox(height: 26);
                          final today = day == now.day;
                          return Container(
                            height: 26,
                            alignment: Alignment.center,
                            decoration: BoxDecoration(
                              color: today ? c.accent : UiColors.transparent,
                              borderRadius: BorderRadius.circular(
                                UiTokens.of(context).xs,
                              ),
                            ),
                            child: Text(
                              '$day',
                              style: UiType.textStyle(
                                12,
                                weight: today
                                    ? FontWeight.w600
                                    : FontWeight.w400,
                                color: today ? c.onAccent : c.textBody,
                                tnum: true,
                              ),
                            ),
                          );
                        },
                      ),
                    ),
                ],
              ),
            ),
        ],
      ),
    );
  }
}

class _TokensPopover extends StatelessWidget {
  const _TokensPopover({
    required this.tokensToday,
    this.computeSummary,
    this.loading = false,
    required this.onOpenCompute,
  });

  final int tokensToday;
  final ComputeSummary? computeSummary;
  final bool loading;
  final VoidCallback onOpenCompute;

  static String _fmt(int n) {
    final s = n.toString();
    final buf = StringBuffer();
    for (var i = 0; i < s.length; i++) {
      if (i > 0 && (s.length - i) % 3 == 0) buf.write(',');
      buf.write(s[i]);
    }
    return buf.toString();
  }

  static String _dollars(int micros) {
    final dollars = micros / 1e6;
    return '\$${dollars.toStringAsFixed(6).replaceFirst(RegExp(r'\.?0+$'), '')}';
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final summary = computeSummary;
    final rows = summary?.rows ?? const <ComputeRow>[];
    final totalCalls = rows.fold<int>(0, (sum, r) => sum + r.count);
    final headerValue = tokensToday > 0
        ? _fmt(tokensToday)
        : (summary != null && totalCalls > 0 ? '$totalCalls calls' : '0');

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      mainAxisSize: MainAxisSize.min,
      children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(8, 4, 8, 6),
          child: Row(
            children: [
              Expanded(
                child: Text(
                  'Tokens today',
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    12,
                    weight: FontWeight.w600,
                    color: c.textMuted,
                  ),
                ),
              ),
              Text(
                headerValue,
                style: UiType.textStyle(
                  15,
                  weight: FontWeight.w600,
                  color: c.textStrong,
                  tnum: true,
                ),
              ),
            ],
          ),
        ),
        Padding(
          padding: const EdgeInsets.fromLTRB(8, 0, 8, 8),
          child: Row(
            children: [
              Expanded(
                child: Text(
                  summary != null ? 'Spent today · Balance' : 'Estimated cost',
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(12, color: c.textMuted),
                ),
              ),
              Text(
                summary != null
                    ? '${_dollars(summary.spentMicros)} · ${_dollars(summary.balanceMicros)}'
                    : 'Idle',
                style: UiType.textStyle(12, color: c.textMuted, tnum: true),
              ),
            ],
          ),
        ),
        const _PopoverDivider(),
        if (loading && summary == null)
          Padding(
            padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 10),
            child: Text(
              'Loading compute usage…',
              style: UiType.textStyle(12, color: c.textMuted),
            ),
          )
        else if (rows.isEmpty)
          Padding(
            padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 10),
            child: Text(
              'No compute activity recorded today',
              style: UiType.textStyle(12, color: c.textMuted),
            ),
          )
        else
          for (final row in rows.take(5))
            Padding(
              padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 5),
              child: Row(
                children: [
                  Expanded(
                    child: Text(
                      row.key,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(12.5, color: c.textBody),
                    ),
                  ),
                  Text(
                    '${row.count} · ${_dollars(row.micros)}',
                    style: UiType.textStyle(12, color: c.textMuted, tnum: true),
                  ),
                ],
              ),
            ),
        const _PopoverDivider(),
        _PopoverItem(
          key: const ValueKey('popover-tokens-open-compute'),
          icon: LucideIcons.coins,
          label: 'Credits and usage',
          trailing: 'Compute',
          onTap: onOpenCompute,
        ),
      ],
    );
  }
}
