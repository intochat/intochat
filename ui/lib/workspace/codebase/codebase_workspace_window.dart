import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import 'codebase_atlas_client.dart';

enum CodebaseWorkspaceTab { atlas, hotspots, workbench }

enum _AtlasStatusFilter { all, hotspots, activeTasks, inhibited }

/// Native Codebase Architecture Atlas & Self-Hosting Workbench (`app.codebase`):
/// - **Atlas 3D / 3-Tier Explorer**: Interactive 3-tier architecture topology
///   (`Bounded Contexts -> Modules -> Hotspot Files`) powered by [UiSplitPane],
///   [WholeBrainScene], [UiMetricTile], [UiMasteryBadge], and [UiCodeFeatureBlock].
/// - **Hotspots & Bloat**: Searchable & filterable table of largest source &
///   test files with LOC, callers, coupled tests, and `-1.0` GI inhibitions.
/// - **Workbench**: Seamless toggle to the underlying `CodebaseSessionScreen` (`ViewHost`).
/// - **1-Click "Grill & Refactor with @Ino"** + **"Compiler Oracle"** closed-loop GI verification.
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
  final _searchCtrl = TextEditingController();

  CodebaseWorkspaceTab _tab = CodebaseWorkspaceTab.atlas;
  _AtlasStatusFilter _statusFilter = _AtlasStatusFilter.all;
  String _searchQuery = '';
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
    _searchCtrl.dispose();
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

  bool _matchesFilter(CodebaseAtlasNodeDto node) {
    final q = _searchQuery.trim().toLowerCase();
    if (q.isNotEmpty) {
      final hay = '${node.label} ${node.subtitle} ${node.relativePath}'
          .toLowerCase();
      if (!hay.contains(q)) return false;
    }
    return switch (_statusFilter) {
      _AtlasStatusFilter.all => true,
      _AtlasStatusFilter.hotspots => node.isHotspot,
      _AtlasStatusFilter.activeTasks => node.activeTaskCount > 0,
      _AtlasStatusFilter.inhibited => node.inhibitionCount > 0,
    };
  }

  String _guessLanguage(String path) {
    final lower = path.toLowerCase();
    if (lower.endsWith('.cs') || lower.endsWith('.csx')) return 'csharp';
    if (lower.endsWith('.dart')) return 'dart';
    if (lower.endsWith('.feature')) return 'gherkin';
    if (lower.endsWith('.json')) return 'json';
    return 'text';
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return ColoredBox(
      color: c.surfacePage,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          _buildTopToolbar(context, c),
          if (_error != null)
            Padding(
              padding: const EdgeInsets.fromLTRB(14, 10, 14, 0),
              child: UiErrorBoundaryCard(
                title: 'Codebase Atlas notice',
                message: FriendlyErrorFormatter.format(
                  _error!,
                  action: 'load Codebase Atlas',
                ).summary,
                detail: _error,
                onRetry: () => unawaited(_refreshAtlas(focusPath: _focusPath)),
              ),
            ),
          if (_lastOracle != null) _buildOracleBanner(c, _lastOracle!),
          Expanded(
            child: switch (_tab) {
              CodebaseWorkspaceTab.atlas => _buildAtlasBody(context, c),
              CodebaseWorkspaceTab.hotspots => _buildHotspotsTable(context, c),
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

  Widget _buildTopToolbar(BuildContext context, UiColors c) {
    final repoName = _atlas.repository.isEmpty
        ? 'No repository opened'
        : _atlas.repository.split(RegExp(r'[/\\]')).last;
    final testPct = (_atlas.testLineRatio * 100).toStringAsFixed(0);
    final subtitle = _atlas.totalLines > 0
        ? '${_atlas.totalFiles} files · ${(_atlas.totalLines / 1000).toStringAsFixed(1)}k LOC · $testPct% tests'
        : 'Bounded Contexts, Modules & Hotspots';

    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        border: Border(bottom: BorderSide(color: c.borderHairline)),
      ),
      child: LayoutBuilder(
        builder: (context, constraints) {
          final compact = constraints.maxWidth < 720;
          final titleRow = Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Container(
                width: 30,
                height: 30,
                alignment: Alignment.center,
                decoration: BoxDecoration(
                  color: c.accentTint,
                  borderRadius: BorderRadius.circular(UiRadius.sm),
                  border: Border.all(color: c.accent.withValues(alpha: 0.25)),
                ),
                child: Icon(LucideIcons.network, size: 16, color: c.accent),
              ),
              const SizedBox(width: 10),
              Flexible(
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      repoName,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(
                        15,
                        weight: FontWeight.w600,
                        color: c.textStrong,
                      ),
                    ),
                    Text(
                      subtitle,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.tabularStyle(12, color: c.textMuted),
                    ),
                  ],
                ),
              ),
              if (_focusPath != null) ...[
                const SizedBox(width: 8),
                UiMixButton.preset(
                  label: 'Scope: $_focusPath',
                  iconData: LucideIcons.x,
                  style: UiMixButtonStyle.soft,
                  compact: true,
                  onPressed: () => unawaited(_refreshAtlas(focusPath: null)),
                ),
              ],
            ],
          );

          final controls = Wrap(
            spacing: 8,
            runSpacing: 8,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              UiSegmentedControl<CodebaseWorkspaceTab>(
                compact: true,
                value: _tab,
                onChanged: (next) => setState(() => _tab = next),
                options: const [
                  UiSegmentedOption(
                    value: CodebaseWorkspaceTab.atlas,
                    label: 'Atlas',
                    icon: LucideIcons.orbit,
                  ),
                  UiSegmentedOption(
                    value: CodebaseWorkspaceTab.hotspots,
                    label: 'Hotspots',
                    icon: LucideIcons.flame,
                  ),
                  UiSegmentedOption(
                    value: CodebaseWorkspaceTab.workbench,
                    label: 'Tree & Tasks',
                    icon: LucideIcons.folderTree,
                  ),
                ],
              ),
              UiMixButton.preset(
                key: const ValueKey('codebase:verify-build-oracle'),
                label: _runningOracle ? 'Building…' : 'Compiler Oracle',
                iconData: LucideIcons.shieldCheck,
                style: UiMixButtonStyle.secondary,
                compact: true,
                loading: _runningOracle,
                allowEllipsis: false,
                onPressed: _runningOracle ? null : _handleVerifyBuildOracle,
              ),
              UiMixIconButton(
                icon: LucideIcons.refreshCw,
                tooltip: 'Refresh Architecture Atlas',
                enabled: !_loading,
                onPressed: _loading
                    ? null
                    : () => unawaited(_refreshAtlas(focusPath: _focusPath)),
              ),
            ],
          );

          if (compact) {
            return Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              mainAxisSize: MainAxisSize.min,
              children: [titleRow, const SizedBox(height: 10), controls],
            );
          }

          return Row(
            children: [
              Expanded(child: titleRow),
              const SizedBox(width: 12),
              controls,
            ],
          );
        },
      ),
    );
  }

  Widget _buildOracleBanner(UiColors c, CodebaseBuildOracleDto oracle) {
    final bg = oracle.succeeded ? c.doneBg : c.errorBg;
    final fg = oracle.succeeded ? c.done : c.error;
    final status = oracle.succeeded
        ? 'Compiler Oracle passed (+1.0 recorded into DecisionGate & Graph B)'
        : 'Compiler Oracle failed (-1.0 recorded · ${oracle.diagnosticCodes.isEmpty ? 'exit ${oracle.exitCode}' : oracle.diagnosticCodes.join(', ')})';
    return Container(
      margin: const EdgeInsets.fromLTRB(14, 10, 14, 0),
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(UiRadius.card),
        border: Border.all(color: fg.withValues(alpha: 0.35)),
      ),
      child: Row(
        children: [
          Icon(
            oracle.succeeded
                ? LucideIcons.circleCheck
                : LucideIcons.octagonAlert,
            size: 16,
            color: fg,
          ),
          const SizedBox(width: 8),
          Expanded(
            child: Text(
              status,
              style: UiType.textStyle(
                12.5,
                weight: FontWeight.w600,
                color: c.textStrong,
              ),
            ),
          ),
          UiMixIconButton(
            icon: LucideIcons.x,
            tooltip: 'Dismiss oracle status',
            size: 24,
            iconSize: 14,
            onPressed: () => setState(() => _lastOracle = null),
          ),
        ],
      ),
    );
  }

  Widget _buildMetricsHeader(BuildContext context, UiColors c) {
    if (_atlas.nodes.isEmpty) return const SizedBox.shrink();
    final hotspotCount = _atlas.nodes.where((n) => n.isHotspot).length;
    final inhibitionCount = _atlas.nodes.fold<int>(
      0,
      (sum, n) => sum + n.inhibitionCount,
    );
    final activeTasks = _atlas.nodes.fold<int>(
      0,
      (sum, n) => sum + n.activeTaskCount,
    );
    final testPct = (_atlas.testLineRatio * 100).toStringAsFixed(0);

    return Padding(
      padding: const EdgeInsets.fromLTRB(14, 12, 14, 0),
      child: LayoutBuilder(
        builder: (context, constraints) {
          final cols = constraints.maxWidth >= 920
              ? 4
              : (constraints.maxWidth >= 560 ? 2 : 1);
          const gap = 10.0;
          final tileWidth = (constraints.maxWidth - gap * (cols - 1)) / cols;
          return Wrap(
            spacing: gap,
            runSpacing: gap,
            children: [
              SizedBox(
                width: tileWidth,
                child: UiMetricTile(
                  tileId: 'codebase-files',
                  appId: 'codebase',
                  title: 'Indexed Files',
                  value: '${_atlas.totalFiles}',
                  delta:
                      '${(_atlas.totalLines / 1000).toStringAsFixed(1)}k LOC',
                  statusLabel:
                      '${_atlas.nodes.where((n) => n.tier == 0).length} contexts',
                  statusTone: TagTone.accent,
                ),
              ),
              SizedBox(
                width: tileWidth,
                child: UiMetricTile(
                  tileId: 'codebase-tests',
                  appId: 'codebase',
                  title: 'Test Coverage Ratio',
                  value: '$testPct%',
                  delta: '${_atlas.testFiles} test files',
                  statusLabel: _atlas.testLineRatio >= 0.25 ? 'Healthy' : 'Low',
                  statusTone: _atlas.testLineRatio >= 0.25
                      ? TagTone.done
                      : TagTone.working,
                ),
              ),
              SizedBox(
                width: tileWidth,
                child: UiMetricTile(
                  tileId: 'codebase-hotspots',
                  appId: 'codebase',
                  title: 'Hotspots & Tasks',
                  value: '$hotspotCount',
                  delta: '$activeTasks active tasks',
                  statusLabel: hotspotCount > 0 ? 'Review' : 'Clear',
                  statusTone: hotspotCount > 0 ? TagTone.working : TagTone.done,
                ),
              ),
              SizedBox(
                width: tileWidth,
                child: UiMetricTile(
                  tileId: 'codebase-inhibitions',
                  appId: 'codebase',
                  title: 'GI Inhibitions',
                  value: '$inhibitionCount',
                  statusLabel: inhibitionCount > 0 ? 'Inhibited' : 'Clean',
                  statusTone: inhibitionCount > 0
                      ? TagTone.error
                      : TagTone.done,
                ),
              ),
            ],
          );
        },
      ),
    );
  }

  Widget _buildAtlasBody(BuildContext context, UiColors c) {
    if (_loading && _atlas.nodes.isEmpty) {
      return Center(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            const UiLottie(
              asset: 'assets/lottie/loading_orbit.json',
              width: 56,
              height: 56,
              fallbackIcon: 'sparkles',
              semanticsLabel: 'Loading Codebase Atlas',
            ),
            const SizedBox(height: 10),
            Text(
              'Indexing Bounded Contexts & Hotspots…',
              style: UiType.textStyle(13.5, color: c.textMuted),
            ),
          ],
        ),
      );
    }

    if (_atlas.nodes.isEmpty) {
      return Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 420),
          child: Padding(
            padding: const EdgeInsets.all(24),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                Container(
                  width: 56,
                  height: 56,
                  alignment: Alignment.center,
                  decoration: BoxDecoration(
                    color: c.surfaceSunk,
                    borderRadius: BorderRadius.circular(UiRadius.card),
                    border: Border.all(color: c.borderHairline),
                  ),
                  child: Icon(
                    LucideIcons.folderSearch,
                    size: 24,
                    color: c.textMuted,
                  ),
                ),
                const SizedBox(height: 14),
                Text(
                  'No repository indexed yet',
                  style: UiType.textStyle(
                    15,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
                const SizedBox(height: 6),
                Text(
                  'Open your workspace repository to explore Bounded Contexts, Modules, and Hotspot files.',
                  textAlign: TextAlign.center,
                  style: UiType.textStyle(
                    13.5,
                    color: c.textMuted,
                    height: 1.4,
                  ),
                ),
                const SizedBox(height: 16),
                UiMixButton.preset(
                  label: 'Open Current Workspace',
                  iconData: LucideIcons.folderOpen,
                  style: UiMixButtonStyle.primary,
                  allowEllipsis: false,
                  onPressed: () async {
                    await _client.openRepository('os');
                    await _refreshAtlas();
                  },
                ),
              ],
            ),
          ),
        ),
      );
    }

    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        _buildMetricsHeader(context, c),
        const SizedBox(height: 12),
        Expanded(
          child: Padding(
            padding: const EdgeInsets.fromLTRB(14, 0, 14, 14),
            child: UiSplitPane(
              collapseBreakpoint: 720,
              sidebarCollapsible: true,
              leadingExtent: 280,
              minLeadingExtent: 220,
              maxLeadingExtent: 380,
              gap: 10,
              extentStorageKey: 'codebase.atlas.tier-sidebar',
              leading: _buildTierSidebar(context, c),
              trailing: _buildSceneAndInspector(context, c),
            ),
          ),
        ),
      ],
    );
  }

  Widget _buildTierSidebar(BuildContext context, UiColors c) {
    final contexts = _atlas.nodes.where((n) => n.tier == 0).toList();
    final filtered = _atlas.nodes.where(_matchesFilter).toList();

    return Container(
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        borderRadius: BorderRadius.circular(UiRadius.card),
        border: Border.all(color: c.borderHairline),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(10, 10, 10, 8),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                UiMixField(
                  label: '',
                  controller: _searchCtrl,
                  placeholder: 'Filter contexts, modules, files…',
                  leadingIcon: 'search',
                  clearable: true,
                  onChanged: (v) => setState(() => _searchQuery = v),
                ),
                const SizedBox(height: 8),
                Wrap(
                  spacing: 6,
                  runSpacing: 6,
                  children: [
                    for (final entry in const [
                      (_AtlasStatusFilter.all, 'All'),
                      (_AtlasStatusFilter.hotspots, 'Hotspots'),
                      (_AtlasStatusFilter.activeTasks, 'Tasks'),
                      (_AtlasStatusFilter.inhibited, 'Inhibited'),
                    ])
                      _FilterPill(
                        label: entry.$2,
                        selected: _statusFilter == entry.$1,
                        onTap: () => setState(() => _statusFilter = entry.$1),
                      ),
                  ],
                ),
              ],
            ),
          ),
          Container(height: 1, color: c.borderHairline),
          Expanded(
            child: filtered.isEmpty
                ? Center(
                    child: Padding(
                      padding: const EdgeInsets.all(16),
                      child: Text(
                        'No matching nodes.',
                        style: UiType.textStyle(13, color: c.textMuted),
                      ),
                    ),
                  )
                : ListView(
                    padding: const EdgeInsets.all(8),
                    children: [
                      if (_searchQuery.trim().isNotEmpty ||
                          _statusFilter != _AtlasStatusFilter.all) ...[
                        Padding(
                          padding: const EdgeInsets.fromLTRB(6, 2, 6, 6),
                          child: Text(
                            'MATCHES (${filtered.length})',
                            style: UiType.textStyle(
                              11.5,
                              weight: FontWeight.w700,
                              color: c.textMuted,
                              letterSpacing: 0.6,
                            ),
                          ),
                        ),
                        for (final node in filtered.take(60))
                          _TierNodeRow(
                            node: node,
                            selected: _selectedNode?.id == node.id,
                            onTap: () => unawaited(_selectAtlasNode(node)),
                          ),
                      ] else ...[
                        Padding(
                          padding: const EdgeInsets.fromLTRB(6, 2, 6, 6),
                          child: Text(
                            'TIER 0 · BOUNDED CONTEXTS',
                            style: UiType.textStyle(
                              11.5,
                              weight: FontWeight.w700,
                              color: c.textMuted,
                              letterSpacing: 0.6,
                            ),
                          ),
                        ),
                        for (final ctx in contexts) ...[
                          _TierNodeRow(
                            node: ctx,
                            selected: _selectedNode?.id == ctx.id,
                            onTap: () => unawaited(_selectAtlasNode(ctx)),
                          ),
                          for (final mod in _atlas.nodes.where(
                            (n) => n.tier == 1 && n.parentId == ctx.id,
                          )) ...[
                            Padding(
                              padding: const EdgeInsets.only(left: 14),
                              child: _TierNodeRow(
                                node: mod,
                                selected: _selectedNode?.id == mod.id,
                                onTap: () => unawaited(_selectAtlasNode(mod)),
                              ),
                            ),
                            for (final hotspot
                                in _atlas.nodes
                                    .where(
                                      (n) =>
                                          n.tier == 2 &&
                                          n.parentId == mod.id &&
                                          (n.isHotspot ||
                                              n.activeTaskCount > 0 ||
                                              n.inhibitionCount > 0),
                                    )
                                    .take(6))
                              Padding(
                                padding: const EdgeInsets.only(left: 28),
                                child: _TierNodeRow(
                                  node: hotspot,
                                  selected: _selectedNode?.id == hotspot.id,
                                  onTap: () =>
                                      unawaited(_selectAtlasNode(hotspot)),
                                ),
                              ),
                          ],
                        ],
                      ],
                    ],
                  ),
          ),
        ],
      ),
    );
  }

  Widget _buildSceneAndInspector(BuildContext context, UiColors c) {
    final layers = _atlas.nodes.where((n) => n.tier == 0).toList();
    final mapPane = Container(
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(UiRadius.card),
        border: Border.all(color: c.borderHairline),
      ),
      clipBehavior: Clip.antiAlias,
      child: Stack(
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
                      child: _FilterPill(
                        label: '${layer.label} (${layer.subtitle})',
                        selected: _selectedNode?.id == layer.id,
                        onTap: () => unawaited(_selectAtlasNode(layer)),
                      ),
                    ),
                ],
              ),
            ),
          ),
        ],
      ),
    );

    final inspector = _buildInspectorPanel(context, c);

    return LayoutBuilder(
      builder: (context, constraints) {
        if (constraints.maxWidth < 720) {
          return Column(
            children: [
              Expanded(flex: 3, child: mapPane),
              const SizedBox(height: 10),
              Expanded(flex: 3, child: inspector),
            ],
          );
        }
        return UiSplitPane(
          collapseBreakpoint: 640,
          leadingExtent: constraints.maxWidth * 0.56,
          minLeadingExtent: 260,
          maxLeadingExtent: constraints.maxWidth - 280,
          gap: 10,
          leading: mapPane,
          trailing: inspector,
        );
      },
    );
  }

  Widget _buildInspectorPanel(BuildContext context, UiColors c) {
    final node = _selectedNode;
    if (node == null) {
      return Container(
        decoration: BoxDecoration(
          color: c.surfaceCard,
          borderRadius: BorderRadius.circular(UiRadius.card),
          border: Border.all(color: c.borderHairline),
        ),
        alignment: Alignment.center,
        padding: const EdgeInsets.all(20),
        child: Text(
          'Select any Bounded Context, Module, or Hotspot File to inspect dependencies and Grill & Refactor with @Ino.',
          textAlign: TextAlign.center,
          style: UiType.textStyle(13, color: c.textMuted, height: 1.4),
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
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(UiRadius.card),
        border: Border.all(color: c.borderHairline),
      ),
      child: ListView(
        padding: const EdgeInsets.all(16),
        children: [
          Wrap(
            spacing: 6,
            runSpacing: 6,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              UiBadge(
                label: 'Tier ${node.tier} · ${node.kind}',
                tone: UiBadgeTone.accent,
                statusBadge: true,
              ),
              if (node.isHotspot)
                const UiBadge(
                  label: 'Hotspot',
                  tone: UiBadgeTone.warning,
                  icon: LucideIcons.flame,
                  statusBadge: true,
                ),
              if (node.inhibitionCount > 0)
                UiMasteryBadge(
                  label: '${node.inhibitionCount} Inhibited',
                  state: 'inhibited',
                )
              else if (node.activeTaskCount == 0 && !node.isHotspot)
                const UiMasteryBadge(label: 'Clean', state: 'mastered'),
            ],
          ),
          const SizedBox(height: 10),
          Text(
            node.label,
            style: UiType.displayStyle(
              20,
              weight: FontWeight.w700,
              color: c.textStrong,
            ),
          ),
          if (node.relativePath.isNotEmpty) ...[
            const SizedBox(height: 4),
            SelectableText(
              node.relativePath,
              style: UiType.codeStyle(12, color: c.textMuted),
            ),
          ],
          const SizedBox(height: 12),
          Wrap(
            spacing: 6,
            runSpacing: 6,
            children: [
              UiBadge(
                label: '${node.lineCount} LOC',
                tone: UiBadgeTone.neutral,
              ),
              UiBadge(
                label: '${node.fileCount} file(s)',
                tone: UiBadgeTone.neutral,
              ),
              if (node.tier == 2)
                UiBadge(
                  label: '${node.callerCount} callers',
                  tone: node.callerCount == 0
                      ? UiBadgeTone.warning
                      : UiBadgeTone.neutral,
                ),
              if (node.activeTaskCount > 0)
                UiBadge(
                  label: '${node.activeTaskCount} active task(s)',
                  tone: UiBadgeTone.accent,
                  statusBadge: true,
                ),
            ],
          ),
          const SizedBox(height: 14),
          Wrap(
            spacing: 8,
            runSpacing: 8,
            children: [
              UiMixButton.preset(
                key: const ValueKey('codebase:grill-in-ino'),
                label: _sendingGrill
                    ? 'Sending to @Ino…'
                    : 'Grill & Refactor with @Ino',
                iconData: LucideIcons.sparkles,
                style: UiMixButtonStyle.primary,
                compact: true,
                loading: _sendingGrill,
                allowEllipsis: false,
                onPressed: _sendingGrill ? null : () => _handleGrillInIno(node),
              ),
              if (node.tier < 2 && node.relativePath.isNotEmpty)
                UiMixButton.preset(
                  label: 'Zoom into slice',
                  iconData: LucideIcons.zoomIn,
                  style: UiMixButtonStyle.secondary,
                  compact: true,
                  allowEllipsis: false,
                  onPressed: () =>
                      unawaited(_refreshAtlas(focusPath: node.relativePath)),
                ),
            ],
          ),
          if (node.zettelSummaries.isNotEmpty) ...[
            const SizedBox(height: 18),
            Text(
              'ARCHITECTURAL NOTES & GRAPH B ZETTELS',
              style: UiType.textStyle(
                11.5,
                weight: FontWeight.w700,
                color: c.textMuted,
                letterSpacing: 0.6,
              ),
            ),
            const SizedBox(height: 8),
            for (final z in node.zettelSummaries)
              Padding(
                padding: const EdgeInsets.only(bottom: 6),
                child: Text(
                  '• $z',
                  style: UiType.textStyle(12.5, color: c.textBody, height: 1.4),
                ),
              ),
          ],
          if (outgoing.isNotEmpty) ...[
            const SizedBox(height: 18),
            Text(
              'LAYER DEPENDENCIES (DB0053 DAG)',
              style: UiType.textStyle(
                11.5,
                weight: FontWeight.w700,
                color: c.textMuted,
                letterSpacing: 0.6,
              ),
            ),
            const SizedBox(height: 8),
            for (final edge in outgoing)
              Padding(
                padding: const EdgeInsets.only(bottom: 6),
                child: Row(
                  children: [
                    Icon(
                      edge.isViolation
                          ? LucideIcons.octagonAlert
                          : LucideIcons.arrowRight,
                      size: 14,
                      color: edge.isViolation ? c.error : c.accent,
                    ),
                    const SizedBox(width: 8),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            edge.toId,
                            style: UiType.textStyle(
                              12.5,
                              weight: FontWeight.w500,
                              color: c.textStrong,
                            ),
                          ),
                          if (edge.label.isNotEmpty)
                            Text(
                              edge.label,
                              style: UiType.textStyle(11.5, color: c.textMuted),
                            ),
                        ],
                      ),
                    ),
                  ],
                ),
              ),
          ],
          if (node.relatedTests.isNotEmpty) ...[
            const SizedBox(height: 18),
            Text(
              'COUPLED TEST FILES (${node.relatedTests.length})',
              style: UiType.textStyle(
                11.5,
                weight: FontWeight.w700,
                color: c.textMuted,
                letterSpacing: 0.6,
              ),
            ),
            const SizedBox(height: 8),
            for (final testPath in node.relatedTests)
              Padding(
                padding: const EdgeInsets.only(bottom: 4),
                child: Text(
                  testPath,
                  style: UiType.codeStyle(11.5, color: c.textBody),
                ),
              ),
          ],
          if (children.isNotEmpty) ...[
            const SizedBox(height: 18),
            Text(
              'CHILD MODULES & HOTSPOTS (${children.length})',
              style: UiType.textStyle(
                11.5,
                weight: FontWeight.w700,
                color: c.textMuted,
                letterSpacing: 0.6,
              ),
            ),
            const SizedBox(height: 8),
            for (final child in children.take(18))
              InkWell(
                borderRadius: BorderRadius.circular(UiRadius.sm),
                onTap: () => unawaited(_selectAtlasNode(child)),
                child: Padding(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 8,
                    vertical: 7,
                  ),
                  child: Row(
                    children: [
                      Expanded(
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text(
                              child.label,
                              style: UiType.textStyle(
                                12.5,
                                weight: FontWeight.w600,
                                color: c.textStrong,
                              ),
                            ),
                            Text(
                              child.subtitle,
                              style: UiType.textStyle(11.5, color: c.textMuted),
                            ),
                          ],
                        ),
                      ),
                      Icon(
                        LucideIcons.chevronRight,
                        size: 15,
                        color: c.textMuted,
                      ),
                    ],
                  ),
                ),
              ),
          ],
          if (_excerptLines.isNotEmpty) ...[
            const SizedBox(height: 18),
            UiCodeFeatureBlock(
              title: node.label,
              language: _guessLanguage(node.relativePath),
              code: _excerptLines.take(35).join('\n'),
              showLineNumbers: false,
              maxHeight: 280,
            ),
          ],
        ],
      ),
    );
  }

  Widget _buildHotspotsTable(BuildContext context, UiColors c) {
    final files = _atlas.nodes
        .where((n) => n.tier == 2 && _matchesFilter(n))
        .toList(growable: false);

    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(14, 12, 14, 8),
          child: Wrap(
            spacing: 10,
            runSpacing: 8,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              SizedBox(
                width: 280,
                child: UiMixField(
                  label: '',
                  controller: _searchCtrl,
                  placeholder: 'Search hotspot files…',
                  leadingIcon: 'search',
                  clearable: true,
                  onChanged: (v) => setState(() => _searchQuery = v),
                ),
              ),
              for (final entry in const [
                (_AtlasStatusFilter.all, 'All files'),
                (_AtlasStatusFilter.hotspots, 'Hotspots'),
                (_AtlasStatusFilter.activeTasks, 'Active tasks'),
                (_AtlasStatusFilter.inhibited, 'Inhibited -1.0'),
              ])
                _FilterPill(
                  label: entry.$2,
                  selected: _statusFilter == entry.$1,
                  onTap: () => setState(() => _statusFilter = entry.$1),
                ),
            ],
          ),
        ),
        Container(height: 1, color: c.borderHairline),
        Expanded(
          child: files.isEmpty
              ? Center(
                  child: Text(
                    'No hotspot files match the current filter.',
                    style: UiType.textStyle(13.5, color: c.textMuted),
                  ),
                )
              : ListView.separated(
                  padding: const EdgeInsets.all(14),
                  itemCount: files.length,
                  separatorBuilder: (_, _) => const SizedBox(height: 8),
                  itemBuilder: (context, index) {
                    final f = files[index];
                    return Container(
                      decoration: BoxDecoration(
                        color: c.surfaceCard,
                        borderRadius: BorderRadius.circular(UiRadius.card),
                        border: Border.all(color: c.borderHairline),
                      ),
                      child: InkWell(
                        borderRadius: BorderRadius.circular(UiRadius.card),
                        onTap: () {
                          setState(() => _tab = CodebaseWorkspaceTab.atlas);
                          unawaited(_selectAtlasNode(f));
                        },
                        child: Padding(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 14,
                            vertical: 12,
                          ),
                          child: Wrap(
                            alignment: WrapAlignment.spaceBetween,
                            crossAxisAlignment: WrapCrossAlignment.center,
                            spacing: 12,
                            runSpacing: 10,
                            children: [
                              Row(
                                mainAxisSize: MainAxisSize.min,
                                children: [
                                  Icon(
                                    f.kind == 'test-file'
                                        ? LucideIcons.flaskConical
                                        : LucideIcons.fileCode,
                                    size: 18,
                                    color: f.isHotspot ? c.working : c.accent,
                                  ),
                                  const SizedBox(width: 12),
                                  ConstrainedBox(
                                    constraints: const BoxConstraints(
                                      maxWidth: 460,
                                    ),
                                    child: Column(
                                      crossAxisAlignment:
                                          CrossAxisAlignment.start,
                                      mainAxisSize: MainAxisSize.min,
                                      children: [
                                        Text(
                                          '${f.label}  ·  ${f.lineCount} LOC',
                                          maxLines: 1,
                                          overflow: TextOverflow.ellipsis,
                                          style: UiType.tabularStyle(
                                            14,
                                            weight: FontWeight.w600,
                                            color: c.textStrong,
                                          ),
                                        ),
                                        const SizedBox(height: 2),
                                        Text(
                                          '${f.relativePath}  (${f.callerCount} callers · ${f.relatedTests.length} coupled tests)',
                                          maxLines: 1,
                                          overflow: TextOverflow.ellipsis,
                                          style: UiType.codeStyle(
                                            12,
                                            color: c.textMuted,
                                          ),
                                        ),
                                      ],
                                    ),
                                  ),
                                ],
                              ),
                              Wrap(
                                spacing: 8,
                                crossAxisAlignment: WrapCrossAlignment.center,
                                children: [
                                  if (f.inhibitionCount > 0)
                                    UiMasteryBadge(
                                      label: '${f.inhibitionCount} Inhibited',
                                      state: 'inhibited',
                                    ),
                                  if (f.isHotspot)
                                    const UiBadge(
                                      label: 'Hotspot',
                                      tone: UiBadgeTone.warning,
                                      statusBadge: true,
                                    ),
                                  UiMixButton.preset(
                                    label: 'Grill in @Ino',
                                    iconData: LucideIcons.sparkles,
                                    style: UiMixButtonStyle.soft,
                                    compact: true,
                                    allowEllipsis: false,
                                    onPressed: _sendingGrill
                                        ? null
                                        : () => _handleGrillInIno(f),
                                  ),
                                ],
                              ),
                            ],
                          ),
                        ),
                      ),
                    );
                  },
                ),
        ),
      ],
    );
  }
}

class _FilterPill extends StatelessWidget {
  const _FilterPill({
    required this.label,
    required this.selected,
    required this.onTap,
  });

  final String label;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(UiRadius.pill),
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
        decoration: BoxDecoration(
          color: selected ? c.accentTint : c.surfaceCard,
          borderRadius: BorderRadius.circular(UiRadius.pill),
          border: Border.all(
            color: selected
                ? c.accent.withValues(alpha: 0.45)
                : c.borderHairline,
          ),
        ),
        child: Text(
          label,
          style: UiType.textStyle(
            12,
            weight: FontWeight.w600,
            color: selected ? c.accent : c.textMuted,
          ),
        ),
      ),
    );
  }
}

class _TierNodeRow extends StatelessWidget {
  const _TierNodeRow({
    required this.node,
    required this.selected,
    required this.onTap,
  });

  final CodebaseAtlasNodeDto node;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final icon = switch (node.tier) {
      0 => LucideIcons.layers,
      1 => LucideIcons.box,
      _ =>
        node.kind == 'test-file'
            ? LucideIcons.flaskConical
            : LucideIcons.fileCode,
    };

    return Padding(
      padding: const EdgeInsets.only(bottom: 2),
      child: InkWell(
        onTap: onTap,
        borderRadius: BorderRadius.circular(UiRadius.xs),
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 6),
          decoration: BoxDecoration(
            color: selected ? c.accentTint : UiColors.transparent,
            borderRadius: BorderRadius.circular(UiRadius.xs),
            border: selected
                ? Border.all(color: c.accent.withValues(alpha: 0.4))
                : null,
          ),
          child: Row(
            children: [
              Icon(
                icon,
                size: 14,
                color: selected
                    ? c.accent
                    : (node.inhibitionCount > 0
                          ? c.error
                          : (node.isHotspot ? c.working : c.textMuted)),
              ),
              const SizedBox(width: 7),
              Expanded(
                child: Text(
                  node.label,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    12.5,
                    weight: selected ? FontWeight.w600 : FontWeight.w500,
                    color: selected ? c.textStrong : c.textBody,
                  ),
                ),
              ),
              if (node.lineCount > 0) ...[
                const SizedBox(width: 6),
                Text(
                  '${node.lineCount}',
                  style: UiType.tabularStyle(11.5, color: c.textSubtle),
                ),
              ],
            ],
          ),
        ),
      ),
    );
  }
}
