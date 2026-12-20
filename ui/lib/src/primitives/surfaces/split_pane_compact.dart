part of 'split_pane.dart';

extension _UiSplitPaneCompact on _UiSplitPaneState {
  Widget _buildCompact(
    BuildContext context, {
    required UiColors c,
    required Widget leading,
    required Widget trailing,
    required bool stretch,
    required bool interactive,
  }) {
    void toggleDrawer() {
      if (!interactive) return;
      _rebuild(() => _compactDrawerOpen = !_compactDrawerOpen);
    }

    final headerBar = Padding(
      padding: const EdgeInsets.only(bottom: 8),
      child: Align(
        alignment: Alignment.centerLeft,
        child: Semantics(
          button: true,
          toggled: _compactDrawerOpen,
          label: _compactDrawerOpen ? 'Hide navigation' : 'Show navigation',
          child: FocusableActionDetector(
            enabled: interactive,
            onShowFocusHighlight: (f) => _rebuild(() => _focusDrawerToggle = f),
            onShowHoverHighlight: (h) => _rebuild(() => _hoverDrawerToggle = h),
            mouseCursor: interactive
                ? SystemMouseCursors.click
                : MouseCursor.defer,
            actions: {
              ActivateIntent: CallbackAction<ActivateIntent>(
                onInvoke: (_) {
                  toggleDrawer();
                  return null;
                },
              ),
            },
            child: GestureDetector(
              key: const ValueKey('split_pane_drawer_toggle'),
              behavior: HitTestBehavior.opaque,
              onTap: interactive ? toggleDrawer : null,
              child: AnimatedContainer(
                duration: _motion(context, UiTokens.of(context).fast),
                height: 32,
                padding: const EdgeInsets.symmetric(horizontal: 10),
                decoration: BoxDecoration(
                  color: _compactDrawerOpen
                      ? c.accentTint
                      : (_hoverDrawerToggle ? c.hoverOverlay : c.surfaceCard),
                  borderRadius: BorderRadius.circular(
                    UiTokens.of(context).button,
                  ),
                  border: Border.all(
                    color: _focusDrawerToggle || _compactDrawerOpen
                        ? c.accent
                        : c.borderInput,
                  ),
                  boxShadow: _focusDrawerToggle
                      ? [
                          BoxShadow(
                            color: c.ring,
                            spreadRadius: 3,
                            blurRadius: 0,
                          ),
                        ]
                      : null,
                ),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Icon(
                      LucideIcons.panelLeft,
                      size: 15,
                      color: _compactDrawerOpen ? c.accent : c.textStrong,
                    ),
                    const SizedBox(width: 6),
                    Text(
                      'Navigation',
                      style: UiType.textStyle(
                        12.5,
                        weight: FontWeight.w600,
                        color: _compactDrawerOpen ? c.accent : c.textStrong,
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ),
        ),
      ),
    );

    final drawerPanel = _compactDrawerOpen
        ? Container(
            key: const ValueKey('split_pane_compact_drawer'),
            margin: const EdgeInsets.only(bottom: 12),
            padding: const EdgeInsets.all(10),
            constraints: const BoxConstraints(maxHeight: 280),
            decoration: BoxDecoration(
              color: c.surfaceSunk,
              borderRadius: BorderRadius.circular(UiTokens.of(context).card),
              border: Border.all(color: c.borderHairline),
            ),
            child: SingleChildScrollView(primary: false, child: leading),
          )
        : const SizedBox.shrink();

    return Column(
      mainAxisSize: stretch ? MainAxisSize.max : MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        headerBar,
        drawerPanel,
        if (stretch) Expanded(child: trailing) else trailing,
      ],
    );
  }

  Widget _buildTrailingOverlay(
    BuildContext context, {
    required UiColors c,
    required double availWidth,
    required Widget leading,
    required Widget trailing,
    required bool interactive,
  }) {
    final panelWidth = math.min(availWidth * 0.92, 560.0);
    return Stack(
      children: [
        Positioned.fill(child: leading),
        if (!_trailingOverlayOpen)
          Positioned(
            top: 10,
            right: 12,
            child: Semantics(
              button: true,
              label: 'Open artifact drawer',
              child: MouseRegion(
                cursor: interactive
                    ? SystemMouseCursors.click
                    : MouseCursor.defer,
                child: GestureDetector(
                  key: const ValueKey('split_pane_trailing_toggle'),
                  onTap: interactive
                      ? () => _rebuild(() => _trailingOverlayOpen = true)
                      : null,
                  child: Container(
                    height: 30,
                    padding: const EdgeInsets.symmetric(horizontal: 10),
                    decoration: BoxDecoration(
                      color: c.accentTint,
                      borderRadius: BorderRadius.circular(
                        UiTokens.of(context).sm,
                      ),
                      border: Border.all(
                        color: c.accent.withValues(alpha: 0.4),
                      ),
                    ),
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Icon(LucideIcons.panelRight, size: 14, color: c.accent),
                        const SizedBox(width: 6),
                        Text(
                          'Artifact',
                          style: UiType.textStyle(
                            12,
                            weight: FontWeight.w600,
                            color: c.accent,
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ),
        if (_trailingOverlayOpen) ...[
          Positioned.fill(
            child: GestureDetector(
              key: const ValueKey('split_pane_trailing_scrim'),
              behavior: HitTestBehavior.opaque,
              onTap: interactive
                  ? () => _rebuild(() => _trailingOverlayOpen = false)
                  : null,
              child: ColoredBox(color: c.textStrong.withValues(alpha: 0.18)),
            ),
          ),
          Positioned(
            top: 0,
            right: 0,
            bottom: 0,
            width: panelWidth,
            child: Container(
              key: const ValueKey('split_pane_trailing_overlay'),
              decoration: BoxDecoration(
                color: c.surfaceElevated,
                border: Border(left: BorderSide(color: c.borderHairline)),
              ),
              child: trailing,
            ),
          ),
        ],
      ],
    );
  }
}
