part of 'chart_card.dart';

extension _ChartCardPlots on _ChartCardState {
  Widget _plot(UiColors c, ChartData d) {
    if (_kind == ChartKind.pie) {
      return _piePlot(c, d);
    }
    final pts = d.points;
    final cmp = d.compare;
    final maxV = [...pts.map((p) => p.value), ...?cmp].reduce(math.max);
    final ticks = _ticks(maxV);
    final top = ticks.last;
    final axisStyle = UiType.textStyle(11.5, color: c.textMuted, tnum: true);
    final labelStyle = UiType.textStyle(
      12,
      weight: FontWeight.w600,
      color: c.textStrong,
      tnum: true,
    );
    final mainMax = pts.map((p) => p.value).reduce(math.max);
    final maxI = pts.indexWhere((p) => p.value == mainMax);
    final lastI = pts.length - 1;

    return LayoutBuilder(
      builder: (context, box) {
        final plotW = box.maxWidth - _ChartCardState._axisWidth;
        final slot = plotW / pts.length;
        double xOf(int i) => _ChartCardState._axisWidth + slot * (i + 0.5);
        double yOf(double v) =>
            10 + (_ChartCardState._plotHeight - 10) * (1 - v / top);

        int? indexAt(double x) {
          final i = ((x - _ChartCardState._axisWidth) / slot).floor();
          return i >= 0 && i < pts.length ? i : null;
        }

        final hi = _hover;
        final isLineLike = _kind == ChartKind.line || _kind == ChartKind.area;
        return SizedBox(
          height: _ChartCardState._plotHeight + 22,
          child: MouseRegion(
            cursor: widget.onSelectPoint != null
                ? SystemMouseCursors.click
                : MouseCursor.defer,
            onHover: (e) =>
                _rebuild(() => _hover = indexAt(e.localPosition.dx)),
            onExit: (_) => _rebuild(() => _hover = null),
            child: GestureDetector(
              behavior: HitTestBehavior.translucent,
              onTapUp: widget.onSelectPoint == null
                  ? null
                  : (details) {
                      final idx = indexAt(details.localPosition.dx);
                      if (idx != null) {
                        _rebuild(() => _hover = idx);
                        widget.onSelectPoint!(idx);
                      }
                    },
              child: Stack(
                clipBehavior: Clip.none,
                children: [
                  Positioned.fill(
                    child: CustomPaint(
                      painter: _ChartPainter(
                        kind: _kind,
                        values: [for (final p in pts) p.value],
                        compare: cmp,
                        context: c.chartContext,
                        top: top,
                        ticks: ticks,
                        axisWidth: _ChartCardState._axisWidth,
                        plotHeight: _ChartCardState._plotHeight,
                        accent: c.accent,
                        accentHover: c.accentHover,
                        grid: c.borderHairline,
                        surface: c.surfaceCard,
                        hover: hi,
                      ),
                    ),
                  ),
                  for (final t in ticks)
                    Positioned(
                      left: 0,
                      width: _ChartCardState._axisWidth - 8,
                      top: yOf(t) - 8,
                      child: Text(
                        d.compact(t),
                        textAlign: TextAlign.right,
                        maxLines: 1,
                        softWrap: false,
                        style: axisStyle,
                      ),
                    ),
                  for (final (i, p) in pts.indexed)
                    Positioned(
                      left: xOf(i) - slot / 2,
                      width: slot,
                      top: _ChartCardState._plotHeight + 6,
                      child: Text(
                        p.label,
                        textAlign: TextAlign.center,
                        style: axisStyle,
                      ),
                    ),
                  for (final i in {maxI, lastI})
                    if (hi != i)
                      if (cmp != null && isLineLike && i == lastI)
                        Positioned(
                          left: xOf(i) - 132,
                          width: 140,
                          top:
                              yOf(pts[i].value) +
                              (pts[i].value >= cmp[i] ? -22 : 8),
                          child: Text(
                            '${d.seriesName}  ${d.compact(pts[i].value)}',
                            textAlign: TextAlign.right,
                            style: labelStyle,
                          ),
                        )
                      else
                        Positioned(
                          left: xOf(i) - 40,
                          width: 80,
                          top: yOf(pts[i].value) - 22,
                          child: Text(
                            d.compact(pts[i].value),
                            textAlign: TextAlign.center,
                            style: labelStyle,
                          ),
                        ),
                  if (cmp != null && isLineLike && hi != lastI)
                    Positioned(
                      left: xOf(lastI) - 132,
                      width: 140,
                      top:
                          yOf(cmp[lastI]) +
                          (cmp[lastI] > pts[lastI].value ? -22 : 8),
                      child: Text(
                        d.compareName,
                        textAlign: TextAlign.right,
                        style: UiType.textStyle(
                          11.5,
                          weight: FontWeight.w500,
                          color: c.textMuted,
                          tnum: true,
                        ),
                      ),
                    ),
                  if (hi != null)
                    Positioned(
                      left: (xOf(hi) - (cmp == null ? 70 : 110)).clamp(
                        0.0,
                        math.max(0.0, box.maxWidth - (cmp == null ? 140 : 220)),
                      ),
                      width: cmp == null ? 140 : 220,
                      top: math.max(
                        0,
                        yOf(math.max(pts[hi].value, cmp?[hi] ?? 0)) -
                            (cmp == null ? 54 : 92),
                      ),
                      child: IgnorePointer(
                        child: Container(
                          key: const ValueKey('chart_tooltip'),
                          padding: const EdgeInsets.symmetric(
                            horizontal: 10,
                            vertical: 7,
                          ),
                          decoration: BoxDecoration(
                            color: c.surfaceCard,
                            borderRadius: BorderRadius.circular(
                              UiTokens.of(context).sm,
                            ),
                            border: Border.all(color: c.borderInput),
                            boxShadow: UiShadows.sm(c),
                          ),
                          child: cmp == null
                              ? Column(
                                  mainAxisSize: MainAxisSize.min,
                                  children: [
                                    Text(
                                      pts[hi].label,
                                      style: UiType.textStyle(
                                        11.5,
                                        color: c.textMuted,
                                      ),
                                    ),
                                    Text(
                                      d.full(pts[hi].value),
                                      style: labelStyle,
                                    ),
                                  ],
                                )
                              : Column(
                                  crossAxisAlignment:
                                      CrossAxisAlignment.stretch,
                                  mainAxisSize: MainAxisSize.min,
                                  children: [
                                    Text(
                                      pts[hi].label,
                                      style: UiType.textStyle(
                                        11.5,
                                        color: c.textMuted,
                                      ),
                                    ),
                                    const SizedBox(height: 3),
                                    for (final (v, name, color) in [
                                      (pts[hi].value, d.seriesName, c.accent),
                                      (cmp[hi], d.compareName, c.chartContext),
                                    ])
                                      Row(
                                        children: [
                                          _Swatch(color: color),
                                          const SizedBox(width: 6),
                                          Expanded(
                                            child: Text(
                                              name,
                                              maxLines: 1,
                                              overflow: TextOverflow.ellipsis,
                                              style: UiType.textStyle(
                                                12,
                                                color: c.textBody,
                                                tnum: true,
                                              ),
                                            ),
                                          ),
                                          const SizedBox(width: 10),
                                          Text(d.full(v), style: labelStyle),
                                        ],
                                      ),
                                    if (d.changeDelta(hi) case final ch?) ...[
                                      const SizedBox(height: 3),
                                      Text(
                                        ch.isSame
                                            ? 'Same as ${d.compareName}'
                                            : '${ch.text} on ${d.compareName}',
                                        style: UiType.textStyle(
                                          11.5,
                                          color: c.textMuted,
                                          tnum: true,
                                        ),
                                      ),
                                    ],
                                  ],
                                ),
                        ),
                      ),
                    ),
                ],
              ),
            ),
          ),
        );
      },
    );
  }
}
