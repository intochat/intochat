part of 'chat_first_shell.dart';

String formatAppTitle(String raw) {
  final norm = raw.trim().toLowerCase().replaceFirst(RegExp(r'^app\.'), '');
  if (norm.isEmpty || norm == 'ino' || norm == 'chat') return 'IntoChat';
  return norm
      .split(RegExp(r'[-_.\s]+'))
      .where((p) => p.isNotEmpty)
      .map((p) => '${p[0].toUpperCase()}${p.substring(1)}')
      .join(' ');
}

enum _SplitPaneTab { preview, diff, logs }

class _SplitPaneFrame extends StatefulWidget {
  const _SplitPaneFrame({
    required this.projection,
    required this.session,
    required this.router,
    required this.showPopOut,
    required this.onPopOut,
    required this.onClose,
  });

  final DesktopWindowProjection projection;
  final BrainSessionController session;
  final ShellActivationRouter router;
  final bool showPopOut;
  final VoidCallback onPopOut;
  final VoidCallback onClose;

  @override
  State<_SplitPaneFrame> createState() => _SplitPaneFrameState();
}

class _SplitPaneFrameState extends State<_SplitPaneFrame> {
  _SplitPaneTab _activeTab = _SplitPaneTab.preview;

  String get _editingLabel {
    final uri = Uri.tryParse(widget.projection.viewportUri);
    final doc = uri?.queryParameters['doc']?.trim();
    if (doc != null && doc.isNotEmpty) return doc;
    return formatAppTitle(widget.projection.title);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Column(
      key: const ValueKey('host-workspace-split-pane'),
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Container(
          height: 44,
          padding: EdgeInsets.symmetric(horizontal: tokens.p12),
          decoration: BoxDecoration(
            color: c.surfaceSunk,
            border: Border(bottom: BorderSide(color: c.borderHairline)),
          ),
          child: Row(
            children: [
              Expanded(
                child: SingleChildScrollView(
                  scrollDirection: Axis.horizontal,
                  child: Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      Container(
                        key: const ValueKey('host-split-editing-chip'),
                        padding: EdgeInsets.symmetric(
                          horizontal: tokens.p8,
                          vertical: tokens.p4,
                        ),
                        decoration: BoxDecoration(
                          color: c.surface,
                          borderRadius: BorderRadius.circular(tokens.pill),
                          border: Border.all(color: c.borderHairline),
                        ),
                        child: Row(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            Icon(
                              LucideIcons.fileEdit,
                              size: 12,
                              color: c.accent,
                            ),
                            SizedBox(width: tokens.p6),
                            Text(
                              'Editing: $_editingLabel',
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                              style: UiType.textStyle(
                                12,
                                weight: FontWeight.w500,
                                color: c.textStrong,
                              ),
                            ),
                          ],
                        ),
                      ),
                      SizedBox(width: tokens.p8),
                      _buildSegmentedTabs(c, tokens),
                    ],
                  ),
                ),
              ),
              if (widget.showPopOut)
                TextButton.icon(
                  key: const ValueKey('host-split-pop-out'),
                  onPressed: widget.onPopOut,
                  icon: Icon(
                    LucideIcons.arrowUpRight,
                    size: 14,
                    color: c.accent,
                  ),
                  label: Text(
                    'Pop Out',
                    style: UiType.textStyle(
                      12,
                      weight: FontWeight.w500,
                      color: c.accent,
                    ),
                  ),
                ),
              IconButton(
                key: const ValueKey('host-split-close'),
                tooltip: 'Close split pane',
                icon: Icon(LucideIcons.x, size: 16, color: c.textMuted),
                onPressed: widget.onClose,
              ),
            ],
          ),
        ),
        Expanded(child: _buildBody(c, tokens)),
      ],
    );
  }

  Widget _buildSegmentedTabs(UiColors c, UiTokens tokens) {
    return Container(
      padding: EdgeInsets.all(tokens.p2),
      decoration: BoxDecoration(
        color: c.surface,
        borderRadius: BorderRadius.circular(tokens.button),
        border: Border.all(color: c.borderHairline),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          _tabButton(
            _SplitPaneTab.preview,
            'Preview',
            'host-split-tab-preview',
            c,
            tokens,
          ),
          _tabButton(
            _SplitPaneTab.diff,
            'Diff',
            'host-split-tab-diff',
            c,
            tokens,
          ),
          _tabButton(
            _SplitPaneTab.logs,
            'Logs',
            'host-split-tab-logs',
            c,
            tokens,
          ),
        ],
      ),
    );
  }

  Widget _tabButton(
    _SplitPaneTab tab,
    String label,
    String keyName,
    UiColors c,
    UiTokens tokens,
  ) {
    final active = _activeTab == tab;
    return InkWell(
      key: ValueKey(keyName),
      borderRadius: BorderRadius.circular(tokens.xs),
      onTap: () => setState(() => _activeTab = tab),
      child: Container(
        padding: EdgeInsets.symmetric(
          horizontal: tokens.p8,
          vertical: tokens.p4,
        ),
        decoration: BoxDecoration(
          color: active ? c.surfaceElevated : UiColors.transparent,
          borderRadius: BorderRadius.circular(tokens.xs),
        ),
        child: Text(
          label,
          style: UiType.textStyle(
            12,
            weight: active ? FontWeight.w600 : FontWeight.w500,
            color: active ? c.textStrong : c.textMuted,
          ),
        ),
      ),
    );
  }

  Widget _buildBody(UiColors c, UiTokens tokens) => switch (_activeTab) {
    _SplitPaneTab.preview => AppSurfaceFactory.build(
      windowId: widget.projection.id,
      appId: widget.projection.appId,
      viewportUri: widget.projection.viewportUri,
      session: widget.session,
      router: widget.router,
      onLaunchApp: (appId, {openInput}) => unawaited(
        widget.router.launchOrFocusApp(appId, openInput: openInput),
      ),
      keyPrefix: 'host-split',
    ),
    _SplitPaneTab.diff => _buildDiagnosticSurface(
      key: const ValueKey('host-split-diff-view'),
      icon: LucideIcons.gitCompare,
      title: 'Live Diff · $_editingLabel',
      subtitle: 'No uncommitted changes for ${widget.projection.viewportUri}.',
      c: c,
      tokens: tokens,
    ),
    _SplitPaneTab.logs => _buildDiagnosticSurface(
      key: const ValueKey('host-split-logs-view'),
      icon: LucideIcons.terminal,
      title: 'Runtime Logs · ${formatAppTitle(widget.projection.appId)}',
      subtitle: 'Streaming output for ${widget.projection.appId} is ready.',
      c: c,
      tokens: tokens,
    ),
  };

  Widget _buildDiagnosticSurface({
    required Key key,
    required IconData icon,
    required String title,
    required String subtitle,
    required UiColors c,
    required UiTokens tokens,
  }) => Container(
    key: key,
    color: c.surface,
    padding: EdgeInsets.all(tokens.p16),
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Row(
          children: [
            Icon(icon, size: 16, color: c.accent),
            SizedBox(width: tokens.p8),
            Expanded(
              child: Text(
                title,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: UiType.textStyle(
                  13,
                  weight: FontWeight.w600,
                  color: c.textStrong,
                ),
              ),
            ),
          ],
        ),
        SizedBox(height: tokens.p8),
        Text(subtitle, style: UiType.textStyle(12, color: c.textMuted)),
      ],
    ),
  );
}
