import 'dart:async';

import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/brain_viz/brain_viz_models.dart';
import '../../src/brain_viz/whole_brain_scene.dart';
import '../../src/composition/brain_session_controller.dart';
import '../../src/nodes/view_host.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import 'codebase_atlas_client.dart';

enum CodebaseWorkspaceTab { atlas, hotspots, workbench }

/// Native Codebase Architecture Atlas & Self-Hosting Workbench (`app.codebase`):
/// - **Atlas 3D / Layers**: Interactive 3-tier architecture topology (`Bounded Contexts -> Modules -> Hotspot Files`)
///   powered by [WholeBrainScene] over real `ICodebaseSession.BuildAtlas` + `ICodeGraph` metrics.
/// - **Hotspots & Bloat**: Ranked table of largest source & test files with LOC, callers, coupled tests, and `-1.0` GI inhibitions.
/// - **Workbench**: Seamless toggle to the underlying `CodebaseSessionScreen` (`ViewHost`) file tree, diff & Kanban tasks.
/// - **1-Click "Grill & Refactor in @Ino"** + **"Run Build Oracle"** closed-loop GI verification.
class CodebaseWorkspaceWindow extends StatefulWidget {
  const CodebaseWorkspaceWindow({
    super.key,
    required this.session,
    required this.viewportUri,
    this.client,
    this.onOpenInoThread,
    this.viewHostOverrides,
  });

  final BrainSessionController session;
  final String viewportUri;
  final CodebaseAtlasClient? client;
  final void Function(String? threadId)? onOpenInoThread;
  final ViewHostOverrides? viewHostOverrides;

  @override
  State<CodebaseWorkspaceWindow> createState() =>
      _CodebaseWorkspaceWindowState();
}

class _CodebaseWorkspaceWindowState extends State<CodebaseWorkspaceWindow> {
  late final CodebaseAtlasClient _client;
  late final InMemoryBrainTelemetryDataSource _atlasDataSource;

  CodebaseWorkspaceTab _tab = CodebaseWorkspaceTab.atlas;
  CodebaseAtlasSnapshotDto _atlas = const CodebaseAtlasSnapshotDto();
  CodebaseAtlasNodeDto? _selectedNode;
  List<String> _excerptLines = const [];
  CodebaseBuildOracleDto? _lastOracle;
  String? _focusPath;
  bool _loading = true;
  bool _runningOracle = false;
  bool _sendingGrill = false;
  String? _error;

  @override
  void initState() {
    super.initState();
    _client = widget.client ?? CodebaseAtlasClient(session: widget.session);
    _atlasDataSource = InMemoryBrainTelemetryDataSource();
    unawaited(_refreshAtlas());
  }

  @override
  void dispose() {
    _atlasDataSource.dispose();
    super.dispose();
  }

  Future<void> _refreshAtlas({String? focusPath}) async {
    setState(() {
      _loading = true;
      _error = null;
      _focusPath = focusPath;
    });
    try {
      final snap = await _client.loadAtlas(focusPath: focusPath);
      if (!mounted) return;
      _atlasDataSource.emitSnapshot(
        snap.toBrainVizSnapshot(brainId: widget.session.brainId),
      );
      setState(() {
        _atlas = snap;
        _loading = false;
        if (_selectedNode != null) {
          _selectedNode = snap.nodes
              .where((n) => n.id == _selectedNode!.id)
              .firstOrNull;
        }
        _selectedNode ??= snap.nodes.where((n) => n.tier == 0).firstOrNull;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _loading = false;
        _error = '$e';
      });
    }
  }

  Future<void> _selectAtlasNode(CodebaseAtlasNodeDto node) async {
    setState(() {
      _selectedNode = node;
      _excerptLines = const [];
    });
    if (node.tier == 2 && node.relativePath.isNotEmpty) {
      try {
        await _client.selectTarget(kind: 'file', path: node.relativePath);
        final lines = await _client.readExcerpt(radius: 30);
        if (mounted && _selectedNode?.id == node.id) {
          setState(() => _excerptLines = lines);
        }
      } catch (_) {}
    }
  }

  Future<void> _handleGrillInIno(CodebaseAtlasNodeDto node) async {
    if (_sendingGrill) return;
    setState(() => _sendingGrill = true);
    try {
      final threadId = await _client.sendGrillAndRefactorToIno(node);
      if (!mounted) return;
      widget.onOpenInoThread?.call(threadId);
    } catch (e) {
      if (mounted) {
        setState(() => _error = 'Could not dispatch to @Ino: $e');
      }
    } finally {
      if (mounted) setState(() => _sendingGrill = false);
    }
  }

  Future<void> _handleVerifyBuildOracle() async {
    if (_runningOracle) return;
    setState(() {
      _runningOracle = true;
      _error = null;
    });
    try {
      final res = await _client.runBuildOracle();
      if (!mounted) return;
      setState(() => _lastOracle = res);
      await _refreshAtlas(focusPath: _focusPath);
    } catch (e) {
      if (mounted) setState(() => _error = 'Build oracle failed: $e');
    } finally {
      if (mounted) setState(() => _runningOracle = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final c = UiTheme.colorsOf(context);
    return ColoredBox(
      color: c.surface,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          _buildTopToolbar(c),
          if (_error != null) _buildErrorBanner(c, _error!),
          if (_lastOracle != null) _buildOracleBanner(c, _lastOracle!),
          Expanded(
            child: switch (_tab) {
              CodebaseWorkspaceTab.atlas => _buildAtlasSplitView(c),
              CodebaseWorkspaceTab.hotspots => _buildHotspotsTable(c),
              CodebaseWorkspaceTab.workbench => ViewHost(
                key: ValueKey('codebase-workbench:${widget.viewportUri}'),
                kind: 'viewport',
                name: widget.viewportUri,
                signals: widget.session.journalFor(widget.viewportUri),
                overrides: widget.viewHostOverrides,
              ),
            },
          ),
        ],
      ),
    );
  }

  Widget _buildTopToolbar(UiColors c) {
    final repoName = _atlas.repository.isEmpty
        ? 'No repository opened'
        : _atlas.repository.split(RegExp(r'[/\\]')).last;
    final testPct = (_atlas.testLineRatio * 100).toStringAsFixed(0);

    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
      decoration: BoxDecoration(
        color: c.surfaceAlt,
        border: Border(bottom: BorderSide(color: c.borderSubtle)),
      ),
      child: Wrap(
        spacing: 10,
        runSpacing: 8,
        crossAxisAlignment: WrapCrossAlignment.center,
        alignment: WrapAlignment.spaceBetween,
        children: [
          Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(LucideIcons.network, size: 18, color: c.accent),
              const SizedBox(width: 8),
              Text(
                repoName,
                style: TextStyle(
                  fontWeight: FontWeight.w700,
                  fontSize: 14,
                  color: c.ink,
                ),
              ),
              if (_atlas.totalLines > 0) ...[
                const SizedBox(width: 10),
                _StatPill(
                  label:
                      '${_atlas.totalFiles} files · ${(_atlas.totalLines / 1000).toStringAsFixed(1)}k LOC ($testPct% tests)',
                  color: c.inkMuted,
                  bg: c.surface,
                ),
              ],
              if (_focusPath != null) ...[
                const SizedBox(width: 8),
                ActionChip(
                  avatar: Icon(LucideIcons.x, size: 13, color: c.accent),
                  label: Text('Scope: $_focusPath'),
                  onPressed: () => unawaited(_refreshAtlas(focusPath: null)),
                ),
              ],
            ],
          ),
          Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              SegmentedButton<CodebaseWorkspaceTab>(
                segments: const [
                  ButtonSegment(
                    value: CodebaseWorkspaceTab.atlas,
                    icon: Icon(LucideIcons.orbit, size: 15),
                    label: Text('Architecture Atlas'),
                  ),
                  ButtonSegment(
                    value: CodebaseWorkspaceTab.hotspots,
                    icon: Icon(LucideIcons.flame, size: 15),
                    label: Text('Hotspots & Bloat'),
                  ),
                  ButtonSegment(
                    value: CodebaseWorkspaceTab.workbench,
                    icon: Icon(LucideIcons.folderTree, size: 15),
                    label: Text('Tree & Tasks'),
                  ),
                ],
                selected: {_tab},
                onSelectionChanged: (next) => setState(() => _tab = next.first),
              ),
              const SizedBox(width: 10),
              OutlinedButton.icon(
                key: const ValueKey('codebase:verify-build-oracle'),
                onPressed: _runningOracle ? null : _handleVerifyBuildOracle,
                icon: _runningOracle
                    ? const SizedBox(
                        width: 14,
                        height: 14,
                        child: CircularProgressIndicator(strokeWidth: 2),
                      )
                    : const Icon(LucideIcons.shieldCheck, size: 15),
                label: Text(_runningOracle ? 'Building...' : 'Compiler Oracle'),
              ),
              const SizedBox(width: 6),
              IconButton(
                tooltip: 'Refresh Architecture Atlas',
                onPressed: _loading
                    ? null
                    : () => unawaited(_refreshAtlas(focusPath: _focusPath)),
                icon: const Icon(LucideIcons.refreshCw, size: 16),
              ),
            ],
          ),
        ],
      ),
    );
  }

  Widget _buildErrorBanner(UiColors c, String message) => Container(
    padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 8),
    color: c.danger.withValues(alpha: 0.14),
    child: Row(
      children: [
        Icon(LucideIcons.triangleAlert, size: 16, color: c.danger),
        const SizedBox(width: 8),
        Expanded(
          child: Text(message, style: TextStyle(color: c.ink, fontSize: 12.5)),
        ),
        IconButton(
          icon: const Icon(LucideIcons.x, size: 14),
          onPressed: () => setState(() => _error = null),
        ),
      ],
    ),
  );

  Widget _buildOracleBanner(UiColors c, CodebaseBuildOracleDto oracle) {
    final color = oracle.succeeded ? c.success : c.danger;
    final status = oracle.succeeded
        ? 'Compiler Oracle PASSED (+1.0 recorded into DecisionGate & Graph B)'
        : 'Compiler Oracle FAILED (-1.0 recorded · diagnostics: ${oracle.diagnosticCodes.isEmpty ? 'exit ${oracle.exitCode}' : oracle.diagnosticCodes.join(', ')})';
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 8),
      color: color.withValues(alpha: 0.14),
      child: Row(
        children: [
          Icon(
            oracle.succeeded
                ? LucideIcons.circleCheck
                : LucideIcons.octagonAlert,
            size: 16,
            color: color,
          ),
          const SizedBox(width: 8),
          Expanded(
            child: Text(
              status,
              style: TextStyle(
                color: c.ink,
                fontWeight: FontWeight.w600,
                fontSize: 12.5,
              ),
            ),
          ),
          IconButton(
            icon: const Icon(LucideIcons.x, size: 14),
            onPressed: () => setState(() => _lastOracle = null),
          ),
        ],
      ),
    );
  }

  Widget _buildAtlasSplitView(UiColors c) {
    if (_loading && _atlas.nodes.isEmpty) {
      return const Center(child: CircularProgressIndicator());
    }
    if (_atlas.nodes.isEmpty) {
      return Center(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(LucideIcons.folderSearch, size: 42, color: c.inkMuted),
            const SizedBox(height: 12),
            Text(
              'Open your workspace repository to visualize Bounded Contexts, Layers & Hotspots.',
              style: TextStyle(color: c.inkMuted),
            ),
            const SizedBox(height: 14),
            FilledButton.icon(
              onPressed: () async {
                await _client.openRepository('os');
                await _refreshAtlas();
              },
              icon: const Icon(LucideIcons.folderOpen, size: 16),
              label: const Text('Open Current Workspace'),
            ),
          ],
        ),
      );
    }

    final layers = _atlas.nodes.where((n) => n.tier == 0).toList();

    return LayoutBuilder(
      builder: (context, constraints) {
        final wide = constraints.maxWidth >= 900;
        final mapPane = Stack(
          fit: StackFit.expand,
          children: [
            WholeBrainScene(
              key: const ValueKey('codebase:atlas-3d-scene'),
              dataSource: _atlasDataSource,
              showTimeline: false,
              showInspector: false,
              autoRotate: false,
              initialZoom: 1.15,
              useLayoutIsolate: false,
              selectedElementId: _selectedNode?.id,
              onSelectNode: (vizNode) {
                final dto = _atlas.nodes
                    .where((n) => n.id == vizNode.id)
                    .firstOrNull;
                if (dto != null) {
                  unawaited(_selectAtlasNode(dto));
                }
              },
            ),
            Positioned(
              left: 12,
              top: 12,
              right: 12,
              child: SingleChildScrollView(
                scrollDirection: Axis.horizontal,
                child: Row(
                  children: [
                    for (final layer in layers)
                      Padding(
                        padding: const EdgeInsets.only(right: 6),
                        child: ChoiceChip(
                          selected: _selectedNode?.id == layer.id,
                          label: Text('${layer.label} (${layer.subtitle})'),
                          onSelected: (_) => unawaited(_selectAtlasNode(layer)),
                        ),
                      ),
                  ],
                ),
              ),
            ),
          ],
        );

        final inspector = _buildInspectorPanel(c);
        if (!wide) {
          return Column(
            children: [
              Expanded(flex: 3, child: mapPane),
              Expanded(flex: 2, child: inspector),
            ],
          );
        }
        return Row(
          children: [
            Expanded(child: mapPane),
            SizedBox(width: 370, child: inspector),
          ],
        );
      },
    );
  }

  Widget _buildInspectorPanel(UiColors c) {
    final node = _selectedNode;
    if (node == null) {
      return Container(
        decoration: BoxDecoration(
          color: c.surfaceAlt,
          border: Border(left: BorderSide(color: c.borderSubtle)),
        ),
        alignment: Alignment.center,
        padding: const EdgeInsets.all(20),
        child: Text(
          'Select any Bounded Context, Slice, or Hotspot File in the Atlas to inspect dependencies and Grill & Refactor with @Ino.',
          textAlign: TextAlign.center,
          style: TextStyle(color: c.inkMuted, fontSize: 13),
        ),
      );
    }

    final children = _atlas.nodes
        .where((n) => n.parentId == node.id)
        .toList(growable: false);
    final outgoing = _atlas.edges
        .where((e) => e.fromId == node.id && e.kind == 'depends')
        .toList(growable: false);

    return Container(
      decoration: BoxDecoration(
        color: c.surfaceAlt,
        border: Border(left: BorderSide(color: c.borderSubtle)),
      ),
      child: ListView(
        padding: const EdgeInsets.all(16),
        children: [
          Row(
            children: [
              _StatPill(
                label: 'TIER ${node.tier} · ${node.kind.toUpperCase()}',
                color: c.accent,
                bg: c.accent.withValues(alpha: 0.12),
              ),
              const Spacer(),
              if (node.isHotspot)
                _StatPill(
                  label: 'HOTSPOT',
                  color: c.warning,
                  bg: c.warning.withValues(alpha: 0.15),
                ),
            ],
          ),
          const SizedBox(height: 10),
          Text(
            node.label,
            style: TextStyle(
              fontSize: 17,
              fontWeight: FontWeight.w700,
              color: c.ink,
            ),
          ),
          const SizedBox(height: 4),
          SelectableText(
            node.relativePath,
            style: TextStyle(
              fontSize: 12,
              fontFamily: 'monospace',
              color: c.inkMuted,
            ),
          ),
          const SizedBox(height: 12),
          Wrap(
            spacing: 8,
            runSpacing: 8,
            children: [
              _StatPill(
                label: '${node.lineCount} LOC',
                color: c.ink,
                bg: c.surface,
              ),
              _StatPill(
                label: '${node.fileCount} file(s)',
                color: c.ink,
                bg: c.surface,
              ),
              if (node.tier == 2)
                _StatPill(
                  label: '${node.callerCount} callers',
                  color: node.callerCount == 0 ? c.warning : c.ink,
                  bg: c.surface,
                ),
              if (node.activeTaskCount > 0)
                _StatPill(
                  label: '${node.activeTaskCount} active task(s)',
                  color: c.accent,
                  bg: c.accent.withValues(alpha: 0.14),
                ),
              if (node.inhibitionCount > 0)
                _StatPill(
                  label: '${node.inhibitionCount} GI -1.0 inhibition(s)',
                  color: c.danger,
                  bg: c.danger.withValues(alpha: 0.14),
                ),
            ],
          ),
          const SizedBox(height: 14),
          FilledButton.icon(
            key: const ValueKey('codebase:grill-in-ino'),
            onPressed: _sendingGrill ? null : () => _handleGrillInIno(node),
            icon: const Icon(LucideIcons.sparkles, size: 16),
            label: Text(
              _sendingGrill
                  ? 'Sending to @Ino...'
                  : 'Grill & Refactor with @Ino',
            ),
          ),
          if (node.tier < 2 && node.relativePath.isNotEmpty) ...[
            const SizedBox(height: 8),
            OutlinedButton.icon(
              onPressed: () =>
                  unawaited(_refreshAtlas(focusPath: node.relativePath)),
              icon: const Icon(LucideIcons.zoomIn, size: 15),
              label: const Text('Zoom Hotspots Into This Slice'),
            ),
          ],
          if (node.zettelSummaries.isNotEmpty) ...[
            const SizedBox(height: 16),
            Text(
              'ARCHITECTURAL NOTES & GRAPH B ZETTELS',
              style: TextStyle(
                fontSize: 11,
                fontWeight: FontWeight.w700,
                color: c.inkMuted,
              ),
            ),
            const SizedBox(height: 6),
            for (final z in node.zettelSummaries)
              Padding(
                padding: const EdgeInsets.only(bottom: 6),
                child: Text(
                  '• $z',
                  style: TextStyle(fontSize: 12.5, color: c.ink),
                ),
              ),
          ],
          if (outgoing.isNotEmpty) ...[
            const SizedBox(height: 16),
            Text(
              'LAYER DEPENDENCIES (DB0053 DAG)',
              style: TextStyle(
                fontSize: 11,
                fontWeight: FontWeight.w700,
                color: c.inkMuted,
              ),
            ),
            const SizedBox(height: 6),
            for (final edge in outgoing)
              ListTile(
                dense: true,
                contentPadding: EdgeInsets.zero,
                leading: Icon(
                  edge.isViolation
                      ? LucideIcons.octagonAlert
                      : LucideIcons.arrowRight,
                  size: 15,
                  color: edge.isViolation ? c.danger : c.accent,
                ),
                title: Text(
                  edge.toId,
                  style: TextStyle(fontSize: 12.5, color: c.ink),
                ),
                subtitle: Text(
                  edge.label,
                  style: TextStyle(fontSize: 11.5, color: c.inkMuted),
                ),
              ),
          ],
          if (node.relatedTests.isNotEmpty) ...[
            const SizedBox(height: 16),
            Text(
              'COUPLED TEST FILES (${node.relatedTests.length})',
              style: TextStyle(
                fontSize: 11,
                fontWeight: FontWeight.w700,
                color: c.inkMuted,
              ),
            ),
            const SizedBox(height: 6),
            for (final testPath in node.relatedTests)
              Padding(
                padding: const EdgeInsets.only(bottom: 4),
                child: Text(
                  testPath,
                  style: TextStyle(
                    fontSize: 11.5,
                    fontFamily: 'monospace',
                    color: c.ink,
                  ),
                ),
              ),
          ],
          if (children.isNotEmpty) ...[
            const SizedBox(height: 16),
            Text(
              'CHILD MODULES & HOTSPOTS (${children.length})',
              style: TextStyle(
                fontSize: 11,
                fontWeight: FontWeight.w700,
                color: c.inkMuted,
              ),
            ),
            const SizedBox(height: 6),
            for (final child in children.take(18))
              ListTile(
                dense: true,
                contentPadding: EdgeInsets.zero,
                title: Text(
                  child.label,
                  style: TextStyle(
                    fontSize: 12.5,
                    fontWeight: FontWeight.w600,
                    color: c.ink,
                  ),
                ),
                subtitle: Text(
                  child.subtitle,
                  style: TextStyle(fontSize: 11.5, color: c.inkMuted),
                ),
                trailing: Icon(
                  LucideIcons.chevronRight,
                  size: 15,
                  color: c.inkMuted,
                ),
                onTap: () => unawaited(_selectAtlasNode(child)),
              ),
          ],
          if (_excerptLines.isNotEmpty) ...[
            const SizedBox(height: 16),
            Text(
              'SOURCE PREVIEW',
              style: TextStyle(
                fontSize: 11,
                fontWeight: FontWeight.w700,
                color: c.inkMuted,
              ),
            ),
            const SizedBox(height: 6),
            Container(
              padding: const EdgeInsets.all(10),
              decoration: BoxDecoration(
                color: c.surface,
                borderRadius: BorderRadius.circular(8),
                border: Border.all(color: c.borderSubtle),
              ),
              child: SelectableText(
                _excerptLines.take(35).join('\n'),
                style: TextStyle(
                  fontFamily: 'monospace',
                  fontSize: 11,
                  color: c.ink,
                ),
              ),
            ),
          ],
        ],
      ),
    );
  }

  Widget _buildHotspotsTable(UiColors c) {
    final files = _atlas.nodes
        .where((n) => n.tier == 2)
        .toList(growable: false);
    if (files.isEmpty) {
      return Center(
        child: Text(
          'No hotspot files indexed yet.',
          style: TextStyle(color: c.inkMuted),
        ),
      );
    }

    return ListView.separated(
      padding: const EdgeInsets.all(16),
      itemCount: files.length,
      separatorBuilder: (_, _) => Divider(color: c.borderSubtle, height: 1),
      itemBuilder: (context, index) {
        final f = files[index];
        return ListTile(
          leading: Icon(
            f.kind == 'test-file'
                ? LucideIcons.flaskConical
                : LucideIcons.fileCode,
            color: f.isHotspot ? c.warning : c.accent,
          ),
          title: Text(
            '${f.label}  ·  ${f.lineCount} LOC',
            style: TextStyle(fontWeight: FontWeight.w600, color: c.ink),
          ),
          subtitle: Text(
            '${f.relativePath}  (${f.callerCount} callers, ${f.relatedTests.length} coupled tests)',
            style: TextStyle(
              fontSize: 12,
              fontFamily: 'monospace',
              color: c.inkMuted,
            ),
          ),
          trailing: FilledButton.tonalIcon(
            onPressed: _sendingGrill ? null : () => _handleGrillInIno(f),
            icon: const Icon(LucideIcons.sparkles, size: 14),
            label: const Text('Grill in @Ino'),
          ),
          onTap: () {
            setState(() => _tab = CodebaseWorkspaceTab.atlas);
            unawaited(_selectAtlasNode(f));
          },
        );
      },
    );
  }
}

class _StatPill extends StatelessWidget {
  const _StatPill({required this.label, required this.color, required this.bg});

  final String label;
  final Color color;
  final Color bg;

  @override
  Widget build(BuildContext context) => Container(
    padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
    decoration: BoxDecoration(
      color: bg,
      borderRadius: BorderRadius.circular(6),
    ),
    child: Text(
      label,
      style: TextStyle(
        fontSize: 11,
        fontWeight: FontWeight.w600,
        color: color,
      ),
    ),
  );
}
