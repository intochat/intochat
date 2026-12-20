part of 'codebase_workspace_window.dart';

extension _CodebaseWorkspaceToolbarExtension on _CodebaseWorkspaceWindowState {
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
                onChanged: (next) => _applyState(() => _tab = next),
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
            onPressed: () => _applyState(() => _lastOracle = null),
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
          final cols = constraints.maxWidth >= 1040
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
                  title: 'Files',
                  value: '${_atlas.totalFiles}',
                  delta:
                      '${(_atlas.totalLines / 1000).toStringAsFixed(1)}k lines',
                  statusLabel:
                      '${_atlas.nodes.where((n) => n.tier == 0).length} areas',
                  statusTone: TagTone.accent,
                ),
              ),
              SizedBox(
                width: tileWidth,
                child: UiMetricTile(
                  tileId: 'codebase-tests',
                  appId: 'codebase',
                  title: 'Tests',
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
                  title: 'Hotspots',
                  value: '$hotspotCount',
                  delta: '$activeTasks open tasks',
                  statusLabel: hotspotCount > 0 ? 'Review' : 'Clear',
                  statusTone: hotspotCount > 0 ? TagTone.working : TagTone.done,
                ),
              ),
              SizedBox(
                width: tileWidth,
                child: UiMetricTile(
                  tileId: 'codebase-inhibitions',
                  appId: 'codebase',
                  title: 'Issues',
                  value: '$inhibitionCount',
                  statusLabel: inhibitionCount > 0 ? 'Attention' : 'Clean',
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
}
