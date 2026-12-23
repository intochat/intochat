part of 'chart_card.dart';

extension _ChartCardPie on _ChartCardState {
  Widget _piePlot(UiColors c, ChartData d) {
    final pts = d.points;
    final total = pts.fold<double>(0, (sum, p) => sum + p.value.abs());
    final shades = <Color>[
      c.accent,
      c.chartContext,
      c.accent.withValues(alpha: 0.65),
      c.textMuted,
      c.borderInput,
      c.accent.withValues(alpha: 0.4),
    ];

    int? sliceAt(Offset pos) {
      if (total <= 0) return null;
      final center = const Offset(
        _ChartCardState._plotHeight / 2,
        _ChartCardState._plotHeight / 2,
      );
      final delta = pos - center;
      final dist = delta.distance;
      final radius = _ChartCardState._plotHeight / 2 - 4;
      if (dist < radius * 0.45 || dist > radius + 6) return null;
      var angle = math.atan2(delta.dy, delta.dx) + math.pi / 2;
      if (angle < 0) angle += math.pi * 2;
      var acc = 0.0;
      for (var i = 0; i < pts.length; i++) {
        acc += (pts[i].value.abs() / total) * math.pi * 2;
        if (angle <= acc) return i;
      }
      return pts.length - 1;
    }

    final hi = _hover != null && _hover! < pts.length ? _hover : null;

    return SizedBox(
      height: _ChartCardState._plotHeight + 22,
      child: Stack(
        clipBehavior: Clip.none,
        children: [
          Row(
            children: [
              SizedBox(
                width: _ChartCardState._plotHeight,
                height: _ChartCardState._plotHeight,
                child: MouseRegion(
                  cursor: widget.onSelectPoint != null
                      ? SystemMouseCursors.click
                      : MouseCursor.defer,
                  onHover: (e) =>
                      _rebuild(() => _hover = sliceAt(e.localPosition)),
                  onExit: (_) => _rebuild(() => _hover = null),
                  child: GestureDetector(
                    behavior: HitTestBehavior.opaque,
                    onTapUp: widget.onSelectPoint == null
                        ? null
                        : (details) {
                            final idx = sliceAt(details.localPosition);
                            if (idx != null) {
                              _rebuild(() => _hover = idx);
                              widget.onSelectPoint!(idx);
                            }
                          },
                    child: CustomPaint(
                      painter: _PiePainter(
                        values: [for (final p in pts) p.value.abs()],
                        colors: shades,
                        surface: c.surfaceCard,
                        hover: hi,
                      ),
                    ),
                  ),
                ),
              ),
              const SizedBox(width: 20),
              Expanded(
                child: SingleChildScrollView(
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      for (final (i, p) in pts.indexed) ...[
                        if (i > 0) const SizedBox(height: 6),
                        MouseRegion(
                          cursor: widget.onSelectPoint != null
                              ? SystemMouseCursors.click
                              : MouseCursor.defer,
                          onEnter: (_) => _rebuild(() => _hover = i),
                          onExit: (_) => _rebuild(() => _hover = null),
                          child: GestureDetector(
                            key: ValueKey('pie_legend_$i'),
                            behavior: HitTestBehavior.opaque,
                            onTap: widget.onSelectPoint == null
                                ? null
                                : () {
                                    _rebuild(() => _hover = i);
                                    widget.onSelectPoint!(i);
                                  },
                            child: Row(
                              children: [
                                _Swatch(color: shades[i % shades.length]),
                                const SizedBox(width: 8),
                                Expanded(
                                  child: Text(
                                    p.label,
                                    maxLines: 1,
                                    overflow: TextOverflow.ellipsis,
                                    style: UiType.textStyle(
                                      13,
                                      weight: hi == i
                                          ? FontWeight.w600
                                          : FontWeight.w400,
                                      color: c.textBody,
                                    ),
                                  ),
                                ),
                                const SizedBox(width: 8),
                                Text(
                                  total <= 0
                                      ? '0%'
                                      : '${((p.value.abs() / total) * 100).round()}%',
                                  style: UiType.textStyle(
                                    12.5,
                                    color: c.textMuted,
                                    tnum: true,
                                  ),
                                ),
                                const SizedBox(width: 10),
                                Text(
                                  d.full(p.value),
                                  style: UiType.textStyle(
                                    13,
                                    weight: FontWeight.w600,
                                    color: c.textStrong,
                                    tnum: true,
                                  ),
                                ),
                              ],
                            ),
                          ),
                        ),
                      ],
                    ],
                  ),
                ),
              ),
            ],
          ),
          if (hi != null)
            Positioned(
              left: 0,
              top: 0,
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
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      Text(
                        pts[hi].label,
                        style: UiType.textStyle(11.5, color: c.textMuted),
                      ),
                      Text(
                        '${d.full(pts[hi].value)} (${total <= 0 ? 0 : ((pts[hi].value.abs() / total) * 100).round()}%)',
                        style: UiType.textStyle(
                          12,
                          weight: FontWeight.w600,
                          color: c.textStrong,
                          tnum: true,
                        ),
                      ),
                    ],
                  ),
                ),
              ),
            ),
        ],
      ),
    );
  }
}

List<double> _ticks(double maxV) {
  if (maxV <= 0) return [0, 1];
  final raw = maxV / 3;
  final mag = math.pow(10, (math.log(raw) / math.ln10).floor()).toDouble();
  final step = [
    1.0,
    2.0,
    2.5,
    5.0,
    10.0,
  ].map((m) => m * mag).firstWhere((s) => s >= raw);
  final n = (maxV / step).ceil();
  return [for (var i = 0; i <= n; i++) step * i];
}
