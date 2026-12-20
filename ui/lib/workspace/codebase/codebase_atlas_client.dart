import 'dart:async';

import 'package:flutter/foundation.dart';

import '../../src/brain_viz/brain_viz_models.dart';
import '../../src/composition/brain_session_controller.dart';
import '../../src/generated/workspace_rpc.dart';
import '../shared/json_map_reader.dart';

part 'codebase_atlas_models.dart';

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
