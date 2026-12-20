part of 'codebase_workspace_window.dart';

extension _CodebaseWorkspaceHotspotsExtension on _CodebaseWorkspaceWindowState {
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
                  onChanged: (v) => _applyState(() => _searchQuery = v),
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
                  onTap: () => _applyState(() => _statusFilter = entry.$1),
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
                      child: MouseRegion(
                        cursor: SystemMouseCursors.click,
                        child: GestureDetector(
                          behavior: HitTestBehavior.opaque,
                          onTap: () {
                            _applyState(
                              () => _tab = CodebaseWorkspaceTab.atlas,
                            );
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
    return MouseRegion(
      cursor: SystemMouseCursors.click,
      child: GestureDetector(
        behavior: HitTestBehavior.opaque,
        onTap: onTap,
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
      child: MouseRegion(
        cursor: SystemMouseCursors.click,
        child: GestureDetector(
          behavior: HitTestBehavior.opaque,
          onTap: onTap,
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
      ),
    );
  }
}
