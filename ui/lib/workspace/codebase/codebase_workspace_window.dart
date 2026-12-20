import 'dart:async';

import 'package:flutter/widgets.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import 'codebase_atlas_client.dart';

part 'codebase_workspace_atlas.dart';
part 'codebase_workspace_hotspots.dart';
part 'codebase_workspace_inspector.dart';
part 'codebase_workspace_scene.dart';
part 'codebase_workspace_toolbar.dart';

enum CodebaseWorkspaceTab { atlas, hotspots, workbench }

enum _AtlasStatusFilter { all, hotspots, activeTasks, inhibited }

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

  void _applyState(VoidCallback fn) {
    if (mounted) setState(fn);
  }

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
}
