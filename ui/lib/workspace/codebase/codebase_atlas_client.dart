import 'dart:async';

import 'package:flutter/foundation.dart';

import '../../src/brain_viz/brain_viz_models.dart';
import '../../src/composition/brain_session_controller.dart';
import '../../src/generated/workspace_rpc.dart';
import '../shared/json_map_reader.dart';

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

  /// Projects the 3-tier Codebase Architecture Atlas onto [BrainVizSnapshot]
  /// so `WholeBrainScene` renders interactive 120Hz 3D semantic zoom natively!
  BrainVizSnapshot toBrainVizSnapshot({String brainId = 'local'}) {
    final vizNodes = <BrainVizNode>[];
    for (final n in nodes) {
      final lobeId = n.tier == 0
          ? n.id
          : (n.parentId.startsWith('ctx:') || n.parentId.startsWith('layer:')
                ? n.parentId
                : 'layer:kernel');
      final kind = switch (n.tier) {
        0 => BrainVizNodeKind.lobe,
        1 =>
          n.kind == 'feature' ? BrainVizNodeKind.screen : BrainVizNodeKind.twin,
        _ =>
          n.kind == 'test-file'
              ? BrainVizNodeKind.memoryEpisode
              : BrainVizNodeKind.script,
      };
      vizNodes.add(
        BrainVizNode(
          id: n.id,
          label: n.label,
          subtitle: n.subtitle,
          lobeId: lobeId,
          tier: n.tier,
          kind: kind,
          neuronUri: n.relativePath,
          contract: n.kind,
          key: n.relativePath,
          status: n.inhibitionCount > 0
              ? 'error'
              : (n.activeTaskCount > 0 ? 'working' : 'active'),
          weight: (1.0 + (n.lineCount / 15000.0)).clamp(0.8, 3.2),
          active: n.activeTaskCount > 0 || n.isHotspot,
          signalsPerMin: (n.callerCount * 2 + n.activeTaskCount * 10)
              .toDouble(),
          isError: n.inhibitionCount > 0,
          metadata: {
            'path': n.relativePath,
            'files': '${n.fileCount}',
            'lines': '${n.lineCount}',
            'callers': '${n.callerCount}',
            'tasks': '${n.activeTaskCount}',
            'inhibitions': '${n.inhibitionCount}',
          },
          isStablePattern: !n.isHotspot && n.inhibitionCount == 0,
        ),
      );
    }

    final vizEdges = <BrainVizEdge>[
      for (final e in edges)
        BrainVizEdge(
          id: e.id,
          fromId: e.fromId,
          toId: e.toId,
          kind: e.isViolation
              ? BrainVizEdgeKind.inhibits
              : (e.kind == 'depends'
                    ? BrainVizEdgeKind.invoke
                    : BrainVizEdgeKind.relation),
          signalAlias: e.label,
          tier: e.kind == 'file' ? 2 : 1,
          weight: e.weight.toDouble().clamp(0.6, 4.0),
          active: e.isViolation || e.kind == 'depends',
        ),
    ];

    return BrainVizSnapshot(
      brainId: brainId,
      revision: totalLines + nodes.length,
      timestampMs: DateTime.now().millisecondsSinceEpoch,
      nodes: vizNodes,
      edges: vizEdges,
    );
  }
}

/// Client facade for `codebase.session` and `chat.workspace` powering the
/// native Codebase Atlas window & 1-click `@Ino` Grill & Refactor workflow.
class CodebaseAtlasClient {
  CodebaseAtlasClient({required this.session})
    : _codebaseRpc = CodebaseSessionRpc(session.callNeuron),
      _chatRpc = ChatWorkspaceRpc(session.callNeuron);

  final BrainSessionController session;
  final CodebaseSessionRpc _codebaseRpc;
  final ChatWorkspaceRpc _chatRpc;

  Future<CodebaseAtlasSnapshotDto> loadAtlas({String? focusPath}) async {
    final json = await _codebaseRpc.buildAtlas(focusPath: focusPath);
    if (json == null) return const CodebaseAtlasSnapshotDto();
    return CodebaseAtlasSnapshotDto.fromJson(json);
  }

  Future<void> openRepository(String repository, {String? solutionPath}) async {
    await _codebaseRpc.open(repository, solutionPath: solutionPath);
  }

  Future<void> selectTarget({
    required String kind,
    String? path,
    int? line,
    String? symbol,
  }) async {
    await _codebaseRpc.select(kind, path: path, line: line, symbol: symbol);
  }

  Future<List<String>> readExcerpt({int? aroundLine, int radius = 35}) async {
    final raw = await _codebaseRpc.readLines(
      aroundLine: aroundLine,
      radius: radius,
    );
    if (raw == null) return const [];
    final list = pickJson(raw, 'value') ?? raw['items'] ?? raw;
    if (list is! List) return const [];
    return [
      for (final item in list)
        if (item is Map)
          '${jsonInt(Map<String, dynamic>.from(item), 'number').toString().padLeft(4)}: ${jsonStr(Map<String, dynamic>.from(item), 'text', trim: false)}',
    ];
  }

  Future<CodebaseBuildOracleDto?> runBuildOracle({String? target}) async {
    final raw = await _codebaseRpc.verifyBuildOracle(
      targetProjectOrSolution: target,
    );
    if (raw == null) return null;
    final map = pickJson(raw, 'value') is Map
        ? Map<String, dynamic>.from(pickJson(raw, 'value') as Map)
        : raw;
    return CodebaseBuildOracleDto.fromJson(map);
  }

  /// Selects the target in `CodebaseSession`, creates/opens a dedicated `@Ino`
  /// architectural review session, and dispatches the structured Grill & Refactor prompt.
  Future<String?> sendGrillAndRefactorToIno(CodebaseAtlasNodeDto node) async {
    if (node.relativePath.isNotEmpty && node.relativePath != '.') {
      final isFile = node.tier == 2 || node.kind.contains('file');
      if (isFile) {
        await selectTarget(kind: 'file', path: node.relativePath);
      }
    }

    final created = await _chatRpc.createInoSession(
      title: 'Grill & Refactor: ${node.label}',
    );
    final unwrapped = created != null && pickJson(created, 'value') is Map
        ? Map<String, dynamic>.from(pickJson(created, 'value') as Map)
        : (created ?? const <String, dynamic>{});
    final threadId =
        jsonStrOrNull(unwrapped, 'threadId') ??
        jsonStrOrNull(unwrapped, 'id') ??
        'conversations/main';

    final testsLine = node.relatedTests.isEmpty
        ? '0 direct test files matched by stem'
        : 'Coupled tests: ${node.relatedTests.join(', ')}';
    final callersLine = node.tier == 2
        ? 'Observed Roslyn callers: ${node.callerCount}.'
        : 'Files in slice: ${node.fileCount}.';

    final prompt =
        '''
Grill & Refactor architectural audit on `${node.relativePath}` (**${node.label}** — ${node.lineCount} LOC, kind: `${node.kind}`).
- $callersLine
- $testsLine

1. **Grill Necessity First**: Based on IntoChat OS Bounded Context rules (`DB0053`), Orleans `Neuron<T>` turn safety (`DB0050`), and Native AOT (`PublishAot`), determine what in `${node.relativePath}` is genuinely needed vs. dead code, hardcoded heuristics, or redundant test/UI boilerplate.
2. **Propose Minimal Cut**: State exact lines/types to delete, collapse, or refactor into idiomatic .NET 11 / Flutter patterns.
3. **Verify via Compiler Oracle**: After applying approved edits, run `codebase_verify_build_oracle` so `DecisionGate` and Graph B record the real compiler verdict (`+1.0` / `-1.0`).''';

    await _chatRpc.sendMessage(threadId, prompt);
    return threadId;
  }
}
