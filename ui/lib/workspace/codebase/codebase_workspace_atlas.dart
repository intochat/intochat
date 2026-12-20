part of 'codebase_workspace_window.dart';

extension _CodebaseWorkspaceAtlasExtension on _CodebaseWorkspaceWindowState {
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
                  onChanged: (v) => _applyState(() => _searchQuery = v),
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
                      (_AtlasStatusFilter.inhibited, 'Issues'),
                    ])
                      _FilterPill(
                        label: entry.$2,
                        selected: _statusFilter == entry.$1,
                        onTap: () =>
                            _applyState(() => _statusFilter = entry.$1),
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
}
