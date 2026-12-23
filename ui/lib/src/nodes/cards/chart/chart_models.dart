enum ChartState { loading, ready, empty, error }

enum ChartKind { columns, line, area, pie }

class ChartPoint {
  const ChartPoint(this.label, this.value);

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

  final String title;
  final List<ChartPoint> points;

  final List<double>? compare;

  final String seriesName;
  final String compareName;

  final String? sourceNeuronUri;

  bool get compares => compare != null;

  String? change(int i) {
    final b = compare?[i];
    if (b == null || b == 0) return null;
    final pct = ((points[i].value - b) / b * 100).round();
    return pct == 0 ? 'same' : '${pct > 0 ? '+' : '−'}${pct.abs()}%';
  }

  final String from;

  final String prefix;
  final String emptyText;
  final String errorText;

  String full(double v) {
    final s = v.round().toString().replaceAllMapped(
      RegExp(r'\B(?=(\d{3})+(?!\d))'),
      (_) => ',',
    );
    return '$prefix$s';
  }

  String compact(double v) {
    if (v >= 1e6) {
      return '$prefix${(v / 1e6).toStringAsFixed(v % 1e6 == 0 ? 0 : 1)}M';
    }
    if (v >= 1e3) return '$prefix${(v / 1e3).round()}K';
    return '$prefix${v.round()}';
  }
}
