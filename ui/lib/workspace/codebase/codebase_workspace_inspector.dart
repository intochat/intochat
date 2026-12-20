part of 'codebase_workspace_window.dart';

extension _CodebaseWorkspaceInspectorExtension
    on _CodebaseWorkspaceWindowState {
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
            Text(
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
              MouseRegion(
                cursor: SystemMouseCursors.click,
                child: GestureDetector(
                  behavior: HitTestBehavior.opaque,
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
                                style: UiType.textStyle(
                                  11.5,
                                  color: c.textMuted,
                                ),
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
}
