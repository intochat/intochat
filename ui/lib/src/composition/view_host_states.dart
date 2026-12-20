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

  Widget _buildWebBrowser(WebBrowserPayload payload, NeuronAction? action) {
    if (action == null) {
      return Center(
        child: Padding(
          padding: const EdgeInsets.all(16),
          child: Text(
            payload.title,
            textAlign: TextAlign.center,
            style: const TextStyle(fontWeight: FontWeight.w600),
          ),
        ),
      );
    }
    final isLocalWasmStudio = payload.uri.trim().startsWith('/artcraft/');
    return UiWebBrowser(
      part: UiWebBrowserPart(
        name: widget.name,
        uri: payload.uri,
        title: payload.title,
      ),
      height: null,
      connection: isLocalWasmStudio ? '' : payload.connection,
      error: isLocalWasmStudio ? '' : payload.error,
      actualUrl: isLocalWasmStudio ? '' : payload.actualUrl,
      onConnect: isLocalWasmStudio
          ? null
          : (port, sessionId) => action(
              WebBrowserConnectAction(
                name: widget.name,
                port: port,
                sessionId: sessionId,
              ),
            ),
      onDisconnect: isLocalWasmStudio
          ? null
          : (sessionId) => action(
              WebBrowserDisconnectAction(
                name: widget.name,
                sessionId: sessionId,
              ),
            ),
      onUnavailable: isLocalWasmStudio
          ? null
          : (reason) => action(
              WebBrowserUnavailableAction(name: widget.name, reason: reason),
            ),
    );
  }
}

class _ReadState extends StatelessWidget {
  const _ReadState({
    required this.viewName,
    required this.state,
    this.inlineChild = false,
    this.error,
    this.onRetry,
  });

  final String viewName;
  final WindowState state;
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
    if (state.status == WindowStatus.loading) {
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
