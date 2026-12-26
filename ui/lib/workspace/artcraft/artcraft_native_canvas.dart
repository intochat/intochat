import 'package:flutter/material.dart';

class ArtCraftNativeCanvas extends StatelessWidget {
  const ArtCraftNativeCanvas({
    super.key,
    required this.studioId,
    required this.embedUrl,
    required this.studioState,
    required this.loading,
    required this.error,
    required this.onReload,
  });

  final String studioId;
  final String embedUrl;
  final Map<String, dynamic>? studioState;
  final bool loading;
  final String? error;
  final VoidCallback onReload;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final colors = theme.colorScheme;
    if (loading && studioState == null) {
      return const Center(child: CircularProgressIndicator());
    }
    if (error != null && studioState == null) {
      return Center(
        child: Padding(
          padding: const EdgeInsets.all(24),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(Icons.error_outline, color: colors.error, size: 28),
              const SizedBox(height: 8),
              Text(error!, textAlign: TextAlign.center),
              const SizedBox(height: 12),
              OutlinedButton.icon(
                onPressed: onReload,
                icon: const Icon(Icons.refresh, size: 16),
                label: const Text('Reload'),
              ),
            ],
          ),
        ),
      );
    }

    final state = studioState ?? const <String, dynamic>{};
    final toolLog = _asList(state['toolLog'] ?? state['history']);
    return ListView(
      padding: const EdgeInsets.all(16),
      children: [
        _buildStudioBody(context, state),
        if (toolLog.isNotEmpty) ...[
          const SizedBox(height: 16),
          Text(
            'Tool Log',
            style: theme.textTheme.titleSmall?.copyWith(
              fontWeight: FontWeight.w600,
            ),
          ),
          const SizedBox(height: 8),
          for (final entry in toolLog.take(12))
            Padding(
              padding: const EdgeInsets.only(bottom: 4),
              child: Text(
                entry is Map
                    ? '${entry['tool'] ?? entry['action'] ?? entry}'
                    : '$entry',
                style: theme.textTheme.bodySmall,
              ),
            ),
        ],
      ],
    );
  }

  Widget _buildStudioBody(BuildContext context, Map<String, dynamic> state) =>
      switch (studioId) {
        'gridcraft' => _buildGridCraft(context, state),
        'photocraft' => _buildPhotoCraft(context, state),
        'figcraft' => _buildFigCraft(context, state),
        'solidcraft' || 'sculta' => _buildScene3D(context, state),
        _ => _buildGenericState(context, state),
      };

  Widget _buildGridCraft(BuildContext context, Map<String, dynamic> state) {
    final cells = _asMap(state['cells']);
    final theme = Theme.of(context);
    final colors = theme.colorScheme;
    if (cells.isEmpty) {
      return Text('No cells persisted yet.', style: theme.textTheme.bodySmall);
    }
    final entries = cells.entries.toList()
      ..sort((a, b) => a.key.compareTo(b.key));
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(
          'GridCraft Cells (${entries.length})',
          style: theme.textTheme.titleSmall?.copyWith(
            fontWeight: FontWeight.w600,
          ),
        ),
        const SizedBox(height: 8),
        Table(
          border: TableBorder.all(color: colors.outlineVariant),
          columnWidths: const {
            0: IntrinsicColumnWidth(),
            1: FlexColumnWidth(2),
            2: FlexColumnWidth(2),
          },
          children: [
            TableRow(
              decoration: BoxDecoration(color: colors.surfaceContainerHighest),
              children: const [
                _CellPad(
                  Text('Cell', style: TextStyle(fontWeight: FontWeight.w600)),
                ),
                _CellPad(
                  Text('Value', style: TextStyle(fontWeight: FontWeight.w600)),
                ),
                _CellPad(
                  Text(
                    'Formula',
                    style: TextStyle(fontWeight: FontWeight.w600),
                  ),
                ),
              ],
            ),
            for (final e in entries) _buildGridRow(e.key, e.value),
          ],
        ),
      ],
    );
  }

  TableRow _buildGridRow(String ref, Object? raw) {
    final map = raw is Map ? Map<String, dynamic>.from(raw) : null;
    return TableRow(
      children: [
        _CellPad(
          Text(ref, style: const TextStyle(fontWeight: FontWeight.w600)),
        ),
        _CellPad(Text(map != null ? '${map['value'] ?? ''}' : '${raw ?? ''}')),
        _CellPad(Text(map != null ? '${map['formula'] ?? ''}' : '')),
      ],
    );
  }

  Widget _buildPhotoCraft(BuildContext context, Map<String, dynamic> state) {
    final layers = _asList(state['layers']);
    final theme = Theme.of(context);
    final colors = theme.colorScheme;
    if (layers.isEmpty) {
      return Text('No layers persisted yet.', style: theme.textTheme.bodySmall);
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(
          'Layer Stack (${layers.length})',
          style: theme.textTheme.titleSmall?.copyWith(
            fontWeight: FontWeight.w600,
          ),
        ),
        const SizedBox(height: 8),
        for (final raw in layers)
          _buildLayerCard(context, _asMap(raw), colors, theme),
      ],
    );
  }

  Widget _buildLayerCard(
    BuildContext context,
    Map<String, dynamic> layer,
    ColorScheme colors,
    ThemeData theme,
  ) {
    final hasMask =
        layer['alphaMask'] == true ||
        layer['hasAlphaMask'] == true ||
        layer['mask'] != null;
    return Container(
      margin: const EdgeInsets.only(bottom: 6),
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
      decoration: BoxDecoration(
        color: colors.surfaceContainerLow,
        borderRadius: BorderRadius.circular(8),
        border: Border.all(color: colors.outlineVariant),
      ),
      child: Row(
        children: [
          Icon(
            layer['visible'] != false ? Icons.visibility : Icons.visibility_off,
            size: 16,
            color: colors.onSurfaceVariant,
          ),
          const SizedBox(width: 8),
          Expanded(
            child: Text(
              '${layer['name'] ?? layer['id'] ?? 'Layer'}',
              style: const TextStyle(fontWeight: FontWeight.w600),
            ),
          ),
          if (hasMask)
            Container(
              margin: const EdgeInsets.only(right: 8),
              padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 2),
              decoration: BoxDecoration(
                color: colors.secondaryContainer,
                borderRadius: BorderRadius.circular(4),
              ),
              child: Text(
                'Alpha Mask',
                style: theme.textTheme.labelSmall?.copyWith(
                  color: colors.onSecondaryContainer,
                ),
              ),
            ),
          Text(
            '${layer['blendMode'] ?? 'normal'}',
            style: theme.textTheme.labelSmall,
          ),
        ],
      ),
    );
  }

  Widget _buildFigCraft(BuildContext context, Map<String, dynamic> state) {
    final tokens = _asMap(state['tokens']);
    final theme = Theme.of(context);
    if (tokens.isEmpty) {
      return Text(
        'No W3C design tokens yet.',
        style: theme.textTheme.bodySmall,
      );
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(
          'W3C Design Tokens (${tokens.length})',
          style: theme.textTheme.titleSmall?.copyWith(
            fontWeight: FontWeight.w600,
          ),
        ),
        const SizedBox(height: 8),
        for (final entry in tokens.entries)
          ListTile(
            dense: true,
            contentPadding: EdgeInsets.zero,
            title: Text(entry.key),
            trailing: Text('${entry.value}'),
          ),
      ],
    );
  }

  Widget _buildScene3D(BuildContext context, Map<String, dynamic> state) {
    final nodes = _asList(state['nodes'] ?? state['scene']);
    final theme = Theme.of(context);
    if (nodes.isEmpty) {
      return Text('3D scene is empty.', style: theme.textTheme.bodySmall);
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(
          '3D Scene Hierarchy (${nodes.length})',
          style: theme.textTheme.titleSmall?.copyWith(
            fontWeight: FontWeight.w600,
          ),
        ),
        const SizedBox(height: 8),
        for (final raw in nodes) ...[
          ListTile(
            dense: true,
            contentPadding: EdgeInsets.zero,
            leading: const Icon(Icons.view_in_ar_outlined, size: 18),
            title: Text(
              '${_asMap(raw)['name'] ?? _asMap(raw)['id'] ?? 'Node'}',
            ),
            trailing: Text(
              '${_asMap(raw)['type'] ?? _asMap(raw)['kind'] ?? 'mesh'}',
              style: theme.textTheme.labelSmall,
            ),
          ),
        ],
      ],
    );
  }

  Widget _buildGenericState(BuildContext context, Map<String, dynamic> state) {
    final theme = Theme.of(context);
    if (state.isEmpty) {
      return Text('Studio ready ($embedUrl)', style: theme.textTheme.bodySmall);
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        for (final e in state.entries.take(20))
          Padding(
            padding: const EdgeInsets.only(bottom: 4),
            child: Text('${e.key}: ${e.value}'),
          ),
      ],
    );
  }

  Map<String, dynamic> _asMap(Object? v) =>
      v is Map ? Map<String, dynamic>.from(v) : const {};
  List<Object?> _asList(Object? v) =>
      v is List ? List<Object?>.from(v) : const [];
}

class _CellPad extends StatelessWidget {
  const _CellPad(this.child);
  final Widget child;
  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
    child: child,
  );
}
