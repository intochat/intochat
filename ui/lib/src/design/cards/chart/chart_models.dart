enum ChartState { loading, ready, empty, error }

/// Columns compare amounts; line/area show a trend over time; pie shows share of whole.
enum ChartKind { columns, line, area, pie }

class ChartPoint {
  const ChartPoint(this.label, this.value);

  /// Short x label, e.g. "Oct".
  final String label;
  final double value;
}

class ChartData {
  const ChartData({
    required this.title,
    required this.points,
    required this.from,
    this.prefix = '',
    this.emptyText = 'Nothing to chart for this period.',
    this.errorText = 'Something stopped the lookup. Nothing changed.',
    this.compare,
    this.seriesName = '',
    this.compareName = '',
    this.sourceNeuronUri,
  });

  /// Names the series. With one series there is no legend box.
  final String title;
  final List<ChartPoint> points;

  /// The same measure for an earlier period (last year), one value per point.
  /// It draws in warm grey behind the accent series, with a legend.
  final List<double>? compare;

  /// Legend names when [compare] is set, e.g. "2026" and "2025".
  final String seriesName;
  final String compareName;

  /// Optional neuron:// URI backing this chart.
  final String? sourceNeuronUri;

  bool get compares => compare != null;

  /// "+12%" against the comparison, or null when there is nothing to compare.
  String? change(int i) {
    final b = compare?[i];
    if (b == null || b == 0) return null;
    final pct = ((points[i].value - b) / b * 100).round();
    return pct == 0 ? 'same' : '${pct > 0 ? '+' : '−'}${pct.abs()}%';
  }

  /// e.g. "Salesforce, closed won".
  final String from;

  /// Currency sign, e.g. "€".
  final String prefix;
  final String emptyText;
  final String errorText;

  /// Full value, e.g. "€186,000".
  String full(double v) {
    final s = v.round().toString().replaceAllMapped(
      RegExp(r'\B(?=(\d{3})+(?!\d))'),
      (_) => ',',
    );
    return '$prefix$s';
  }

  /// Compact value for axis ticks and labels, e.g. "€420K", "€1.2M".
  String compact(double v) {
    if (v >= 1e6) {
      return '$prefix${(v / 1e6).toStringAsFixed(v % 1e6 == 0 ? 0 : 1)}M';
    }
    if (v >= 1e3) return '$prefix${(v / 1e3).round()}K';
    return '$prefix${v.round()}';
  }
}

