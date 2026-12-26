final class GiMetricsModel {
  const GiMetricsModel({
    required this.m1TaskAccuracy,
    required this.m4System1Offload,
    required this.m6Recall,
    required this.m7Inhibition,
    this.system1MedianMs = 0.4,
    this.system1Tokens = 0,
  });

  final double m1TaskAccuracy;
  final double m4System1Offload;
  final double m6Recall;
  final double m7Inhibition;
  final double system1MedianMs;
  final int system1Tokens;

  factory GiMetricsModel.fromJson(Map<String, dynamic> json) {
    return GiMetricsModel(
      m1TaskAccuracy: _asDouble(json['m1TaskAccuracy']),
      m4System1Offload: _asDouble(json['m4System1Offload']),
      m6Recall: _asDouble(json['m6Recall']),
      m7Inhibition: _asDouble(json['m7Inhibition']),
      system1MedianMs: _asDouble(json['system1MedianMs'], fallback: 0.4),
      system1Tokens: _asInt(json['system1Tokens']),
    );
  }
}

final class GiEpochPoint {
  const GiEpochPoint({
    required this.epochId,
    required this.score,
    required this.knotCount,
    required this.edgeCount,
    required this.promotedRuleCount,
  });

  final String epochId;
  final double score;
  final int knotCount;
  final int edgeCount;
  final int promotedRuleCount;

  factory GiEpochPoint.fromJson(Map<String, dynamic> json) {
    return GiEpochPoint(
      epochId: _asString(json['epochId']),
      score: _asDouble(json['score']),
      knotCount: _asInt(json['knotCount']),
      edgeCount: _asInt(json['edgeCount']),
      promotedRuleCount: _asInt(json['promotedRuleCount']),
    );
  }
}

final class GiScorecardModel {
  const GiScorecardModel({
    required this.brainId,
    required this.epochId,
    required this.compositeGiIqScore,
    required this.knotCount,
    required this.edgeCount,
    required this.promotedRuleCount,
    required this.metrics,
    required this.history,
    required this.installedKnowledgePacks,
  });

  final String brainId;
  final String epochId;
  final double compositeGiIqScore;
  final int knotCount;
  final int edgeCount;
  final int promotedRuleCount;
  final GiMetricsModel metrics;
  final List<GiEpochPoint> history;
  final List<String> installedKnowledgePacks;

  factory GiScorecardModel.fromJson(Map<String, dynamic> json) {
    final rawMetrics = json['metrics'];
    final metricsMap = rawMetrics is Map<String, dynamic>
        ? rawMetrics
        : const <String, dynamic>{};

    final rawHistory = json['history'];
    final historyList = rawHistory is List<dynamic>
        ? rawHistory
              .whereType<Map<String, dynamic>>()
              .map(GiEpochPoint.fromJson)
              .toList(growable: false)
        : const <GiEpochPoint>[];

    final rawPacks = json['installedKnowledgePacks'];
    final packsList = rawPacks is List<dynamic>
        ? rawPacks
              .map((Object? item) => item.toString())
              .toList(growable: false)
        : const <String>[];

    return GiScorecardModel(
      brainId: _asString(json['brainId']),
      epochId: _asString(json['epochId']),
      compositeGiIqScore: _asDouble(json['compositeGiIqScore']),
      knotCount: _asInt(json['knotCount']),
      edgeCount: _asInt(json['edgeCount']),
      promotedRuleCount: _asInt(json['promotedRuleCount']),
      metrics: GiMetricsModel.fromJson(metricsMap),
      history: historyList,
      installedKnowledgePacks: packsList,
    );
  }
}

double _asDouble(Object? value, {double fallback = 0.0}) {
  if (value is num) {
    return value.toDouble();
  }
  if (value is String) {
    return double.tryParse(value) ?? fallback;
  }
  return fallback;
}

int _asInt(Object? value, {int fallback = 0}) {
  if (value is int) {
    return value;
  }
  if (value is num) {
    return value.toInt();
  }
  if (value is String) {
    return int.tryParse(value) ?? fallback;
  }
  return fallback;
}

String _asString(Object? value, {String fallback = ''}) {
  return value is String ? value : fallback;
}
