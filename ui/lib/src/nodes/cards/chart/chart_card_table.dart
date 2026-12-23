part of 'chart_card.dart';

extension _ChartCardTable on _ChartCardState {
  Widget _tableView(UiColors c, ChartData d) => Container(
    decoration: BoxDecoration(
      borderRadius: BorderRadius.circular(UiTokens.of(context).button),
      border: Border.all(color: c.borderHairline),
    ),
    child: Column(
      children: [
        if (d.compares)
          Container(
            padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 7),
            color: c.surfaceSunk,
            child: Row(
              children: [
                const Spacer(),
                for (final (w, t) in [
                  (96.0, d.compareName),
                  (12.0, ''),
                  (96.0, d.seriesName),
                  (64.0, 'Change'),
                ])
                  SizedBox(
                    width: w,
                    child: Text(
                      t,
                      textAlign: TextAlign.right,
                      style: UiType.textStyle(
                        11.5,
                        weight: FontWeight.w600,
                        color: c.textMuted,
                        tnum: true,
                      ),
                    ),
                  ),
              ],
            ),
          ),
        for (final (i, p) in d.points.indexed)
          Container(
            padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 7),
            decoration: BoxDecoration(
              border: i == 0 && !d.compares
                  ? null
                  : Border(top: BorderSide(color: c.borderHairline)),
            ),
            child: Row(
              children: [
                Expanded(
                  child: Text(
                    p.label,
                    style: UiType.textStyle(13, color: c.textBody),
                  ),
                ),
                if (d.compares) ...[
                  SizedBox(
                    width: 96,
                    child: Text(
                      d.full(d.compare![i]),
                      textAlign: TextAlign.right,
                      style: UiType.textStyle(
                        13,
                        color: c.textBody,
                        tnum: true,
                      ),
                    ),
                  ),
                  const SizedBox(width: 12),
                ],
                SizedBox(
                  width: 96,
                  child: Text(
                    d.full(p.value),
                    textAlign: TextAlign.right,
                    style: UiType.textStyle(
                      13,
                      weight: FontWeight.w600,
                      color: c.textStrong,
                      tnum: true,
                    ),
                  ),
                ),
                if (d.compares)
                  SizedBox(
                    width: 64,
                    child: Text(
                      d.changeDelta(i)?.text ?? '',
                      textAlign: TextAlign.right,
                      style: UiType.textStyle(
                        13,
                        color: c.textMuted,
                        tnum: true,
                      ),
                    ),
                  ),
              ],
            ),
          ),
      ],
    ),
  );
}
