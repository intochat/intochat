part of 'chat_workspace_client.dart';

final class GiTurnReceiptDto {
  const GiTurnReceiptDto({
    this.turnId = '',
    this.timestampUtc,
    this.usedSystemOneFastPath = false,
    this.executionPath = 'system-2-assisted',
    this.decisionGateMode = 'Abstain',
    this.activeVennHeadId,
    this.selectedRoute = 'none',
    this.confidence = 0.0,
    this.gateLatencyMs = 0.0,
    this.wokenZettelCount = 0,
    this.wokenZettelIds = const [],
    this.storedEntityIds = const [],
    this.estimatedTokensOffloaded = 0,
    this.activeSkillIds = const [],
    this.outcomeStatus = 'Pending',
    this.triggeredRecompile = false,
    this.autoCompileVersion = 0,
  });

  factory GiTurnReceiptDto.fromJson(Map<String, dynamic> json) {
    final wokenIds = List<String>.unmodifiable(
      jsonStringList(json, 'wokenZettelIds'),
    );
    return GiTurnReceiptDto(
      turnId: jsonStr(json, 'turnId'),
      timestampUtc: jsonDateOrNull(json, 'timestampUtc'),
      usedSystemOneFastPath: jsonBool(json, 'usedSystemOneFastPath'),
      executionPath:
          jsonStrOrNull(json, 'executionPath') ?? 'system-2-assisted',
      decisionGateMode: jsonStrOrNull(json, 'decisionGateMode') ?? 'Abstain',
      activeVennHeadId: jsonStrOrNull(json, 'activeVennHeadId'),
      selectedRoute: jsonStrOrNull(json, 'selectedRoute') ?? 'none',
      confidence: jsonDouble(json, 'confidence'),
      gateLatencyMs: jsonDouble(json, 'gateLatencyMs'),
      wokenZettelCount: jsonInt(
        json,
        'wokenZettelCount',
        fallback: wokenIds.length,
      ),
      wokenZettelIds: wokenIds,
      storedEntityIds: List<String>.unmodifiable(
        jsonStringList(json, 'storedEntityIds'),
      ),
      estimatedTokensOffloaded: jsonInt(json, 'estimatedTokensOffloaded'),
      activeSkillIds: List<String>.unmodifiable(
        jsonStringList(json, 'activeSkillIds'),
      ),
      outcomeStatus: jsonStrOrNull(json, 'outcomeStatus') ?? 'Pending',
      triggeredRecompile: jsonBool(json, 'triggeredRecompile'),
      autoCompileVersion: jsonInt(json, 'autoCompileVersion'),
    );
  }

  Map<String, dynamic> toJson() => {
    'turnId': turnId,
    if (timestampUtc != null)
      'timestampUtc': timestampUtc!.toUtc().toIso8601String(),
    'usedSystemOneFastPath': usedSystemOneFastPath,
    'executionPath': executionPath,
    'decisionGateMode': decisionGateMode,
    if (activeVennHeadId != null) 'activeVennHeadId': activeVennHeadId,
    'selectedRoute': selectedRoute,
    'confidence': confidence,
    'gateLatencyMs': gateLatencyMs,
    'wokenZettelCount': wokenZettelCount,
    'wokenZettelIds': wokenZettelIds,
    'storedEntityIds': storedEntityIds,
    'estimatedTokensOffloaded': estimatedTokensOffloaded,
    'activeSkillIds': activeSkillIds,
    'outcomeStatus': outcomeStatus,
    'triggeredRecompile': triggeredRecompile,
    'autoCompileVersion': autoCompileVersion,
  };

  final String turnId;
  final DateTime? timestampUtc;
  final bool usedSystemOneFastPath;
  final String executionPath;
  final String decisionGateMode;
  final String? activeVennHeadId;
  final String selectedRoute;
  final double confidence;
  final double gateLatencyMs;
  final int wokenZettelCount;
  final List<String> wokenZettelIds;
  final List<String> storedEntityIds;
  final int estimatedTokensOffloaded;
  final List<String> activeSkillIds;
  final String outcomeStatus;
  final bool triggeredRecompile;
  final int autoCompileVersion;
}

enum RichEmbedKind {
  codePatch,
  skillBundle,
  ciRun,
  casFile,
  pinnedScreen,
  poll;

  static RichEmbedKind parse(Object? raw) {
    if (raw is int) {
      return switch (raw) {
        1 => RichEmbedKind.skillBundle,
        2 => RichEmbedKind.ciRun,
        3 => RichEmbedKind.casFile,
        4 => RichEmbedKind.pinnedScreen,
        5 => RichEmbedKind.poll,
        _ => RichEmbedKind.codePatch,
      };
    }
    return switch ('${raw ?? ''}'.trim().toLowerCase().replaceAll('_', '')) {
      'skillbundle' => RichEmbedKind.skillBundle,
      'cirun' => RichEmbedKind.ciRun,
      'casfile' => RichEmbedKind.casFile,
      'pinnedscreen' => RichEmbedKind.pinnedScreen,
      'poll' => RichEmbedKind.poll,
      _ => RichEmbedKind.codePatch,
    };
  }
}

final class RichEmbedDto {
  const RichEmbedDto({
    required this.kind,
    required this.title,
    this.subtitle,
    this.targetId,
    this.casSha256,
    this.payloadJson,
    this.languageOrMime,
    this.sizeBytes,
  });

  factory RichEmbedDto.fromJson(Map<String, dynamic> json) => RichEmbedDto(
    kind: RichEmbedKind.parse(pickJson(json, 'kind')),
    title: jsonStr(json, 'title'),
    subtitle: jsonStrOrNull(json, 'subtitle'),
    targetId: jsonStrOrNull(json, 'targetId'),
    casSha256: jsonStrOrNull(json, 'casSha256'),
    payloadJson: jsonStrOrNull(json, 'payloadJson'),
    languageOrMime: jsonStrOrNull(json, 'languageOrMime'),
    sizeBytes: jsonIntOrNull(json, 'sizeBytes'),
  );

  final RichEmbedKind kind;
  final String title;
  final String? subtitle;
  final String? targetId;
  final String? casSha256;
  final String? payloadJson;
  final String? languageOrMime;
  final int? sizeBytes;
}
