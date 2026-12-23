part of 'codebase_atlas_client.dart';

@immutable
final class CodebaseAtlasNodeDto {
  const CodebaseAtlasNodeDto({
    required this.id,
    required this.label,
    required this.subtitle,
    required this.tier,
    required this.kind,
    required this.parentId,
    required this.relativePath,
    required this.fileCount,
    required this.lineCount,
    required this.callerCount,
    required this.activeTaskCount,
    required this.inhibitionCount,
    required this.isHotspot,
    this.relatedTests = const [],
    this.zettelSummaries = const [],
  });

  factory CodebaseAtlasNodeDto.fromJson(Map<String, dynamic> json) {
    List<String> readStrings(String key) {
      final raw = pickJson(json, key);
      if (raw is! List) return const [];
      return [
        for (final item in raw)
          if ('$item'.trim().isNotEmpty) '$item'.trim(),
      ];
    }

    return CodebaseAtlasNodeDto(
      id: jsonStr(json, 'id', trim: false),
      label: jsonStr(json, 'label', trim: false),
      subtitle: jsonStr(json, 'subtitle', trim: false),
      tier: jsonInt(json, 'tier'),
      kind: jsonStr(json, 'kind').isEmpty ? 'module' : jsonStr(json, 'kind'),
      parentId: jsonStr(json, 'parentId', trim: false),
      relativePath: jsonStr(json, 'relativePath', trim: false),
      fileCount: jsonInt(json, 'fileCount'),
      lineCount: jsonInt(json, 'lineCount'),
      callerCount: jsonInt(json, 'callerCount'),
      activeTaskCount: jsonInt(json, 'activeTaskCount'),
      inhibitionCount: jsonInt(json, 'inhibitionCount'),
      isHotspot: jsonBool(json, 'isHotspot'),
      relatedTests: List.unmodifiable(readStrings('relatedTests')),
      zettelSummaries: List.unmodifiable(readStrings('zettelSummaries')),
    );
  }

  final String id;
  final String label;
  final String subtitle;
  final int tier;
  final String kind;
  final String parentId;
  final String relativePath;
  final int fileCount;
  final int lineCount;
  final int callerCount;
  final int activeTaskCount;
  final int inhibitionCount;
  final bool isHotspot;
  final List<String> relatedTests;
  final List<String> zettelSummaries;
}

@immutable
final class CodebaseAtlasEdgeDto {
  const CodebaseAtlasEdgeDto({
    required this.id,
    required this.fromId,
    required this.toId,
    required this.kind,
    required this.label,
    required this.weight,
    required this.isViolation,
  });

  factory CodebaseAtlasEdgeDto.fromJson(Map<String, dynamic> json) =>
      CodebaseAtlasEdgeDto(
        id: jsonStr(json, 'id', trim: false),
        fromId: jsonStr(json, 'fromId', trim: false),
        toId: jsonStr(json, 'toId', trim: false),
        kind: jsonStr(json, 'kind').isEmpty ? 'depends' : jsonStr(json, 'kind'),
        label: jsonStr(json, 'label', trim: false),
        weight: jsonInt(json, 'weight', fallback: 1),
        isViolation: jsonBool(json, 'isViolation'),
      );

  final String id;
  final String fromId;
  final String fromToKey = '';
  final String toId;
  final String kind;
  final String label;
  final int weight;
  final bool isViolation;
}

@immutable
final class CodebaseBuildOracleDto {
  const CodebaseBuildOracleDto({
    required this.succeeded,
    required this.exitCode,
    required this.diagnosticCodes,
    required this.diffSummary,
    required this.outputExcerpt,
  });

  factory CodebaseBuildOracleDto.fromJson(Map<String, dynamic> json) {
    final rawCodes = pickJson(json, 'diagnosticCodes');
    final codes = <String>[
      if (rawCodes is List)
        for (final c in rawCodes)
          if ('$c'.trim().isNotEmpty) '$c'.trim(),
    ];
    return CodebaseBuildOracleDto(
      succeeded: jsonBool(json, 'succeeded'),
      exitCode: jsonInt(json, 'exitCode'),
      diagnosticCodes: List.unmodifiable(codes),
      diffSummary: jsonStr(json, 'diffSummary', trim: false),
      outputExcerpt: jsonStr(json, 'outputExcerpt', trim: false),
    );
  }

  final bool succeeded;
  final int exitCode;
  final List<String> diagnosticCodes;
  final String diffSummary;
  final String outputExcerpt;
}

@immutable
final class CodebaseAtlasSnapshotDto {
  const CodebaseAtlasSnapshotDto({
    this.repository = '',
    this.solutionPath,
    this.totalFiles = 0,
    this.totalLines = 0,
    this.testFiles = 0,
    this.testLines = 0,
    this.nodes = const [],
    this.edges = const [],
  });

  factory CodebaseAtlasSnapshotDto.fromJson(Map<String, dynamic> json) {
    final unwrapped = pickJson(json, 'value') is Map
        ? Map<String, dynamic>.from(pickJson(json, 'value') as Map)
        : json;
    final rawNodes = jsonMapList(unwrapped, 'nodes');
    final rawEdges = jsonMapList(unwrapped, 'edges');
    return CodebaseAtlasSnapshotDto(
      repository: jsonStr(unwrapped, 'repository', trim: false),
      solutionPath: jsonStrOrNull(unwrapped, 'solutionPath', trim: false),
      totalFiles: jsonInt(unwrapped, 'totalFiles'),
      totalLines: jsonInt(unwrapped, 'totalLines'),
      testFiles: jsonInt(unwrapped, 'testFiles'),
      testLines: jsonInt(unwrapped, 'testLines'),
      nodes: List.unmodifiable([
        for (final n in rawNodes) CodebaseAtlasNodeDto.fromJson(n),
      ]),
      edges: List.unmodifiable([
        for (final e in rawEdges) CodebaseAtlasEdgeDto.fromJson(e),
      ]),
    );
  }

  final String repository;
  final String? solutionPath;
  final int totalFiles;
  final int totalLines;
  final int testFiles;
  final int testLines;
  final List<CodebaseAtlasNodeDto> nodes;
  final List<CodebaseAtlasEdgeDto> edges;

  double get testLineRatio => totalLines <= 0 ? 0.0 : testLines / totalLines;
}
