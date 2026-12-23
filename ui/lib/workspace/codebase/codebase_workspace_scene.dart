part of 'codebase_workspace_window.dart';

extension _CodebaseWorkspaceSceneExtension on _CodebaseWorkspaceWindowState {
  Widget _buildSceneAndInspector(BuildContext context, UiColors c) {
    final layers = _atlas.nodes.where((n) => n.tier == 0).toList();
    final mapPane = Container(
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(UiRadius.card),
        border: Border.all(color: c.borderHairline),
      ),
      clipBehavior: Clip.antiAlias,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          if (layers.isNotEmpty)
            Padding(
              padding: const EdgeInsets.fromLTRB(12, 12, 12, 8),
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
          Expanded(
            child: ListView.separated(
              padding: const EdgeInsets.fromLTRB(12, 0, 12, 12),
              itemCount: _atlas.nodes.length,
              separatorBuilder: (_, _) => const SizedBox(height: 6),
              itemBuilder: (context, index) {
                final node = _atlas.nodes[index];
                final selected = _selectedNode?.id == node.id;
                return GestureDetector(
                  onTap: () => unawaited(_selectAtlasNode(node)),
                  child: Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 10,
                      vertical: 8,
                    ),
                    decoration: BoxDecoration(
                      color: selected ? c.surfaceCard : c.surfacePage,
                      borderRadius: BorderRadius.circular(UiRadius.card),
                      border: Border.all(
                        color: selected ? c.accent : c.borderHairline,
                      ),
                    ),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          node.label,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: UiType.textStyle(
                            13,
                            weight: FontWeight.w600,
                            color: c.textStrong,
                          ),
                        ),
                        if (node.subtitle.isNotEmpty)
                          Text(
                            node.subtitle,
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: UiType.textStyle(12, color: c.textMuted),
                          ),
                      ],
                    ),
                  ),
                );
              },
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
}
