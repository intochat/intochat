part of 'view_host.dart';

extension _ViewHostSurfacesExtension on _ViewHostState {
  Widget _buildViewport(
    BuildContext context, {
    required UiViewRef? root,
    required String? error,
  }) {
    if (root != null) {
      final motion = UiMotion(
        contentKey: '${root.kind}:${root.name}',
        child: _child(root),
      );
      if (error != null && error.isNotEmpty) {
        return Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Padding(
              padding: const EdgeInsets.all(8),
              child: Text(
                error,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: TextStyle(color: Theme.of(context).colorScheme.error),
              ),
            ),
            Expanded(child: motion),
          ],
        );
      }
      return motion;
    }
    final detail = (error != null && error.trim().isNotEmpty)
        ? error.trim()
        : 'The requested surface could not be loaded or is no longer installed.';
    return _ViewportUnavailableCard(detail: detail, onReload: _reload);
  }

  Widget _buildWebBrowser(WebBrowserPayload payload, NeuronAction? action) =>
      _WebBrowserSurfaceCard(
        title: payload.title.isEmpty ? payload.uri : payload.title,
        uri: payload.uri,
        onReload: _reload,
        onOpen: action == null
            ? null
            : () => unawaited(
                action(
                  ActAction(
                    neuron: widget.name,
                    target: 'web-browser',
                    signal: 'open',
                    value: payload.uri,
                  ),
                ),
              ),
      );
}

class _ReadState extends StatelessWidget {
  const _ReadState({
    required this.viewName,
    this.inlineChild = false,
    this.error,
    this.onRetry,
  });

  final String viewName;
  final bool inlineChild;
  final Object? error;
  final VoidCallback? onRetry;

  String get _shortLabel {
    final trimmed = viewName.trim();
    if (trimmed.isEmpty) return 'component';
    final slash = trimmed.lastIndexOf('/');
    final tail = slash >= 0 && slash + 1 < trimmed.length
        ? trimmed.substring(slash + 1)
        : trimmed;
    return tail == 'view' ? 'view' : tail;
  }

  @override
  Widget build(BuildContext context) {
    if (error == null) {
      final skeleton = EmbedSkeleton(compact: inlineChild);
      return inlineChild
          ? skeleton
          : Center(
              child: ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: 420),
                child: skeleton,
              ),
            );
    }

    final friendly = FriendlyErrorFormatter.format(
      error ?? 'The server did not return a view.',
      action: 'load $_shortLabel',
    );

    if (!inlineChild) {
      return Center(
        child: Padding(
          padding: const EdgeInsets.all(16),
          child: UiErrorBoundaryCard(
            title: 'Could not load $_shortLabel',
            message: friendly.summary,
            detail: friendly.technicalDetails,
            retryLabel: 'Retry',
            onRetry: onRetry,
          ),
        ),
      );
    }

    final errorNode = ErrorLineNode(
      what: 'Could not load $_shortLabel',
      detail: friendly.summary,
      action: onRetry == null
          ? null
          : const ButtonNode(
              key: 'retry',
              label: 'Retry',
              command: null,
              intent: null,
              enabled: true,
              tone: 'neutral',
              automationName: 'Retry',
              tooltip: null,
              visible: true,
              style: 'secondary',
              icon: null,
              small: true,
              variant: ButtonVariant.secondary,
              size: ControlSize.sm,
              loading: false,
              leading: null,
              trailing: null,
            ),
    );
    final retryCtx = NodeContext(
      view: viewName,
      send: onRetry == null ? null : (_) async => null,
    );
    final line = ErrorLineView(
      node: errorNode,
      ctx: retryCtx,
      onAction: onRetry,
    );
    return line;
  }
}

class _ViewportUnavailableCard extends StatelessWidget {
  const _ViewportUnavailableCard({
    required this.detail,
    required this.onReload,
  });

  final String detail;
  final VoidCallback onReload;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final colors = theme.colorScheme;
    return Center(
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 420),
        child: Container(
          margin: const EdgeInsets.all(24),
          padding: const EdgeInsets.all(20),
          decoration: BoxDecoration(
            color: colors.surface,
            borderRadius: BorderRadius.circular(12),
            border: Border.all(color: colors.outlineVariant),
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Row(
                children: [
                  Icon(
                    Icons.layers_clear_outlined,
                    size: 20,
                    color: colors.onSurfaceVariant,
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: Text(
                      'This app view is unavailable',
                      style: theme.textTheme.titleSmall?.copyWith(
                        fontWeight: FontWeight.w600,
                        color: colors.onSurface,
                      ),
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 8),
              Text(
                detail,
                style: theme.textTheme.bodySmall?.copyWith(
                  color: colors.onSurfaceVariant,
                ),
              ),
              const SizedBox(height: 16),
              OutlinedButton.icon(
                onPressed: onReload,
                icon: const Icon(Icons.refresh, size: 16),
                label: const Text('Reload'),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

class _WebBrowserSurfaceCard extends StatelessWidget {
  const _WebBrowserSurfaceCard({
    required this.title,
    required this.uri,
    required this.onReload,
    this.onOpen,
  });

  final String title;
  final String uri;
  final VoidCallback onReload;
  final VoidCallback? onOpen;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final colors = theme.colorScheme;
    return Center(
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 460),
        child: Container(
          margin: const EdgeInsets.all(24),
          padding: const EdgeInsets.all(20),
          decoration: BoxDecoration(
            color: colors.surface,
            borderRadius: BorderRadius.circular(12),
            border: Border.all(color: colors.outlineVariant),
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Row(
                children: [
                  Icon(Icons.public, size: 20, color: colors.primary),
                  const SizedBox(width: 10),
                  Expanded(
                    child: Text(
                      title,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: theme.textTheme.titleSmall?.copyWith(
                        fontWeight: FontWeight.w600,
                        color: colors.onSurface,
                      ),
                    ),
                  ),
                ],
              ),
              if (uri.isNotEmpty && title != uri) ...[
                const SizedBox(height: 10),
                Container(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 10,
                    vertical: 6,
                  ),
                  decoration: BoxDecoration(
                    color: colors.surfaceContainerHighest,
                    borderRadius: BorderRadius.circular(8),
                  ),
                  child: Text(
                    uri,
                    maxLines: 2,
                    overflow: TextOverflow.ellipsis,
                    style: theme.textTheme.bodySmall?.copyWith(
                      color: colors.onSurfaceVariant,
                    ),
                  ),
                ),
              ],
              const SizedBox(height: 16),
              Row(
                children: [
                  OutlinedButton.icon(
                    onPressed: onReload,
                    icon: const Icon(Icons.refresh, size: 16),
                    label: const Text('Reload'),
                  ),
                  if (onOpen != null) ...[
                    const SizedBox(width: 8),
                    FilledButton.icon(
                      onPressed: onOpen,
                      icon: const Icon(Icons.open_in_new, size: 16),
                      label: const Text('Open'),
                    ),
                  ],
                ],
              ),
            ],
          ),
        ),
      ),
    );
  }
}
