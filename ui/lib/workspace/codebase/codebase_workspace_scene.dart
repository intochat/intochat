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
}
