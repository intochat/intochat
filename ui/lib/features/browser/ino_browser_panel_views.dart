part of 'ino_browser_panel.dart';

extension _InoBrowserPanelViews on _InoBrowserPanelState {
  Widget _buildToolbar(UiColors c, UiTypeSet type) {
    final quickLinks = <(String, String)>[
      ('Linear', 'https://linear.app'),
      ('GitHub', 'https://github.com'),
      ('Local', _resolvedApiOrigin),
    ];
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
      decoration: BoxDecoration(
        color: c.chrome,
        border: Border(bottom: BorderSide(color: c.borderHairline)),
      ),
      child: LayoutBuilder(
        builder: (context, constraints) {
          final isCompact = constraints.maxWidth < 520;
          final urlField = _buildUrlField(c, type);
          final actions = _buildToolbarActions(c, quickLinks);
          if (isCompact) {
            return Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              mainAxisSize: MainAxisSize.min,
              children: [
                Row(
                  children: [
                    Expanded(child: urlField),
                    const SizedBox(width: 6),
                    actions[0],
                    const SizedBox(width: 4),
                    actions[1],
                  ],
                ),
                const SizedBox(height: 6),
                Wrap(spacing: 6, runSpacing: 4, children: actions.sublist(2)),
              ],
            );
          }
          return Row(
            children: [
              Expanded(child: urlField),
              const SizedBox(width: 8),
              for (var i = 0; i < actions.length; i++) ...[
                if (i > 0) const SizedBox(width: 6),
                actions[i],
              ],
            ],
          );
        },
      ),
    );
  }

  Widget _buildUrlField(UiColors c, UiTypeSet type) => Container(
    height: 36,
    padding: const EdgeInsets.symmetric(horizontal: 14),
    decoration: BoxDecoration(
      color: c.surface,
      borderRadius: BorderRadius.circular(9999),
      border: Border.all(
        color: _urlFocused ? c.accent : c.borderHairline,
        width: _urlFocused ? 1.5 : 1,
      ),
    ),
    child: Row(
      children: [
        Icon(
          LucideIcons.globe,
          size: 14,
          color: _urlFocused ? c.accent : c.textMuted,
        ),
        const SizedBox(width: 8),
        Expanded(
          child: TextField(
            key: const ValueKey('ino-browser-url-field'),
            controller: _urlController,
            focusNode: _urlFocus,
            style: type.meta.copyWith(color: c.textStrong),
            decoration: InputDecoration(
              isDense: true,
              filled: false,
              border: InputBorder.none,
              enabledBorder: InputBorder.none,
              focusedBorder: InputBorder.none,
              contentPadding: EdgeInsets.zero,
              hintText: 'Search or enter website…',
              hintStyle: type.caption.copyWith(color: c.textSubtle),
            ),
            onSubmitted: (v) => unawaited(_navigate(v.trim())),
          ),
        ),
      ],
    ),
  );

  List<Widget> _buildToolbarActions(
    UiColors c,
    List<(String, String)> quickLinks,
  ) => [
    UiMixIconButton(
      key: const ValueKey('ino-browser-go-btn'),
      icon: LucideIcons.arrowRight,
      tooltip: 'Open URL',
      size: 32,
      iconSize: 16,
      onPressed: () => unawaited(_navigate(_urlController.text.trim())),
    ),
    UiMixIconButton(
      key: const ValueKey('ino-browser-refresh-btn'),
      icon: LucideIcons.refreshCw,
      tooltip: 'Reload page',
      size: 32,
      iconSize: 15,
      onPressed: () => unawaited(_navigate(_urlController.text.trim())),
    ),
    for (final (label, target) in quickLinks)
      _buildQuickLinkChip(c, label, target),
  ];

  Widget _buildQuickLinkChip(UiColors c, String label, String target) {
    final active = _urlController.text == target;
    return InkWell(
      borderRadius: BorderRadius.circular(9999),
      onTap: () => unawaited(_navigate(target)),
      child: Container(
        height: 28,
        padding: const EdgeInsets.symmetric(horizontal: 12),
        alignment: Alignment.center,
        decoration: BoxDecoration(
          color: active ? c.accent : c.surface,
          borderRadius: BorderRadius.circular(9999),
          border: Border.all(color: active ? c.accent : c.borderHairline),
        ),
        child: Text(
          label,
          style: UiType.textStyle(
            12,
            weight: FontWeight.w500,
            color: active ? Colors.white : c.textBody,
          ),
        ),
      ),
    );
  }

  Widget _buildErrorBanner() => Padding(
    padding: const EdgeInsets.fromLTRB(14, 12, 14, 0),
    child: UiErrorBoundaryCard(
      key: const ValueKey('ino-browser-error-card'),
      title: 'Could not open this page',
      message: FriendlyErrorFormatter.format(
        _error!,
        action: 'load this page',
      ).summary,
      detail: _error,
      retryLabel: 'Try again',
      onRetry: () => unawaited(_navigate(_urlController.text.trim())),
    ),
  );

  Widget _buildBody(UiColors c, UiTokens tokens) {
    if (_winReady && _winWebView != null) {
      return Webview(_winWebView!);
    }
    if (_loading) {
      return Center(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            UiLottie(
              asset: 'assets/lottie/loading_orbit.json',
              width: 44,
              height: 44,
              fallbackIcon: 'globe',
              fallbackColor: c.accent,
            ),
            const SizedBox(height: 10),
            Text(
              'Loading page…',
              style: UiType.textStyle(13, color: c.textMuted),
            ),
          ],
        ),
      );
    }
    if (_snapshotTitle.isEmpty && _snapshotLinks.isEmpty) {
      return _buildEmptyState(c, tokens);
    }
    return _buildSnapshotList(c, tokens);
  }

  Widget _buildEmptyState(UiColors c, UiTokens tokens) => Center(
    child: Padding(
      padding: const EdgeInsets.all(24),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          Container(
            width: 52,
            height: 52,
            decoration: BoxDecoration(
              color: c.surfaceSunk,
              borderRadius: BorderRadius.circular(tokens.card),
              border: Border.all(color: c.borderHairline),
            ),
            child: Icon(LucideIcons.globe, size: 24, color: c.textMuted),
          ),
          const SizedBox(height: 12),
          Text(
            'Ino Browser',
            style: UiType.textStyle(
              15,
              weight: FontWeight.w600,
              color: c.textStrong,
            ),
          ),
          const SizedBox(height: 4),
          Text(
            'Enter a URL above or pick a quick destination to browse.',
            textAlign: TextAlign.center,
            style: UiType.textStyle(13, color: c.textMuted),
          ),
        ],
      ),
    ),
  );

  Widget _buildSnapshotList(UiColors c, UiTokens tokens) => ListView(
    padding: const EdgeInsets.all(16),
    children: [
      if (_snapshotTitle.isNotEmpty)
        Padding(
          padding: const EdgeInsets.only(bottom: 12),
          child: Text(
            _snapshotTitle,
            style: UiType.textStyle(
              15,
              weight: FontWeight.w600,
              color: c.textStrong,
            ),
          ),
        ),
      Container(
        decoration: BoxDecoration(
          color: c.surfaceCard,
          borderRadius: BorderRadius.circular(tokens.card),
          border: Border.all(color: c.borderHairline),
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            for (var i = 0; i < _snapshotLinks.length; i++) ...[
              if (i > 0) Container(height: 1, color: c.borderHairline),
              _BrowserSnapshotRow(
                name: (_snapshotLinks[i]['name'] as String?) ?? '',
                selector: (_snapshotLinks[i]['selector'] as String?) ?? '',
                onTap: () {
                  final href = _snapshotLinks[i]['selector'] as String?;
                  if (href != null && href.startsWith('http')) {
                    unawaited(_navigate(href));
                  }
                },
              ),
            ],
          ],
        ),
      ),
    ],
  );
}

class _BrowserSnapshotRow extends StatelessWidget {
  const _BrowserSnapshotRow({
    required this.name,
    required this.selector,
    required this.onTap,
  });

  final String name;
  final String selector;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final type = UiType.of(context);
    return InkWell(
      onTap: onTap,
      child: Padding(
        padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
        child: Row(
          children: [
            Icon(LucideIcons.link, size: 14, color: c.accent),
            const SizedBox(width: 10),
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                mainAxisSize: MainAxisSize.min,
                children: [
                  Text(
                    name.isEmpty ? selector : name,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      13,
                      weight: FontWeight.w500,
                      color: c.textStrong,
                    ),
                  ),
                  if (selector.isNotEmpty) ...[
                    const SizedBox(height: 2),
                    Text(
                      selector,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: type.caption.copyWith(color: c.textMuted),
                    ),
                  ],
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }
}
