part of 'app_shell_view.dart';

extension _AppShellViewWide on _AppShellViewState {
  Widget _buildWideShell({
    required BuildContext context,
    required UiColors c,
    required AppShellNode node,
    required NodeContext inner,
    required BoxConstraints constraints,
    required bool boundedHeight,
    required bool boundedWidth,
    required Widget bodyWidget,
    required bool bodyFills,
  }) {
        Widget scrollPane(
          Node paneNode,
          Widget rendered, {
          EdgeInsets? padding,
        }) {
          if (!boundedHeight || NodeRenderer.fills(paneNode)) {
            return rendered;
          }
          return SingleChildScrollView(
            primary: false,
            padding: padding ?? const EdgeInsets.only(bottom: 10),
            child: rendered,
          );
        }

        final transition = parseViewTransition(node.transition);
        final bodySignature = shellBodyTransitionSignature(
          node.body,
          node.transition,
        );

        final Widget rawMain = boundedHeight
            ? (bodyFills
                  ? bodyWidget
                  : SingleChildScrollView(
                      primary: false,
                      padding: const EdgeInsets.only(bottom: 10),
                      child: bodyWidget,
                    ))
            : bodyWidget;

        final Widget mainArea = UiViewTransition(
          transition: transition,
          signature: bodySignature,
          child: rawMain,
        );

        final hasSidebar = node.sidebar != null;
        final hasInspector = node.inspector != null;
        final showSidebar = hasSidebar && !_sidebarCollapsed;
        final showInspector = hasInspector && !_inspectorCollapsed;

        final contentAvailWidth = boundedWidth
            ? math.max(0.0, constraints.maxWidth - 16.0)
            : 1440.0;
        final minBodyReserve = math.min(220.0, contentAvailWidth * 0.32);
        var maxSideBudget = math.max(
          0.0,
          contentAvailWidth -
              minBodyReserve -
              (showSidebar && node.sidebarResizable
                  ? kResizableSashHitWidth
                  : 0.0) -
              (showInspector ? kResizableSashHitWidth : 0.0),
        );

        double effectiveSidebar = 0;
        if (showSidebar) {
          final rawSide = _sidebarWidth.clamp(
            kShellSidebarMinWidth,
            kShellSidebarMaxWidth,
          );
          final cap = showInspector ? maxSideBudget * 0.46 : maxSideBudget;
          effectiveSidebar = cap >= kShellSidebarMinWidth
              ? rawSide.clamp(kShellSidebarMinWidth, cap)
              : math.max(0.0, cap);
          maxSideBudget = math.max(0.0, maxSideBudget - effectiveSidebar);
        }

        double effectiveInspector = 0;
        if (showInspector) {
          final rawInsp = _inspectorWidth.clamp(
            kShellInspectorMinWidth,
            kShellInspectorMaxWidth,
          );
          effectiveInspector = maxSideBudget >= kShellInspectorMinWidth
              ? rawInsp.clamp(
                  kShellInspectorMinWidth,
                  math.min(kShellInspectorMaxWidth, maxSideBudget),
                )
              : math.max(0.0, maxSideBudget);
        }

        final sidebarToggle = hasSidebar && node.paneToggles
            ? _buildPaneToggle(
                c: c,
                identifier: 'key:shell-toggle-sidebar',
                buttonKey: 'shell-toggle-sidebar',
                icon: LucideIcons.panelLeft,
                expanded: !_sidebarCollapsed,
                expandLabel: 'Expand sidebar',
                collapseLabel: 'Collapse sidebar',
                enabled: ctx.enabled,
                onToggle: () =>
                    _rebuild(() => _sidebarCollapsed = !_sidebarCollapsed),
              )
            : null;

        final inspectorToggle = hasInspector && node.paneToggles
            ? _buildPaneToggle(
                c: c,
                identifier: 'key:shell-toggle-inspector',
                buttonKey: 'shell-toggle-inspector',
                icon: LucideIcons.panelRight,
                expanded: !_inspectorCollapsed,
                expandLabel: 'Expand inspector',
                collapseLabel: 'Collapse inspector',
                enabled: ctx.enabled,
                onToggle: () =>
                    _rebuild(() => _inspectorCollapsed = !_inspectorCollapsed),
              )
            : null;

        final hasSideRails = showSidebar || showInspector;
        final isEdgeToEdge =
            node.edgeToEdge ||
            hasSideRails ||
            (node.body is WebBrowserNode &&
                node.sidebar == null &&
                node.inspector == null);

        final Widget paddedMainArea = hasSideRails && !node.edgeToEdge
            ? Padding(
                padding: const EdgeInsets.fromLTRB(12, 8, 12, 10),
                child: mainArea,
              )
            : mainArea;

        final panesRow = Row(
          crossAxisAlignment: boundedHeight
              ? CrossAxisAlignment.stretch
              : CrossAxisAlignment.start,
          children: [
            if (showSidebar) ...[
              Container(
                key: const ValueKey('shell-sidebar-pane'),
                width: effectiveSidebar,
                padding: const EdgeInsets.fromLTRB(8, 10, 8, 10),
                decoration: BoxDecoration(
                  color: c.surfaceSunk,
                  border: Border(
                    right: BorderSide(color: c.borderHairline, width: 1),
                  ),
                ),
                child: scrollPane(
                  node.sidebar!,
                  NodeRenderer.render(node.sidebar!, inner),
                ),
              ),
              if (node.sidebarResizable)
                UiResizableSash(
                  key: const ValueKey('shell_sidebar_sash'),
                  semanticsIdentifier: 'key:shell-sash-sidebar',
                  label: 'Resize sidebar',
                  enabled: ctx.enabled,
                  onDelta: (dx) {
                    _rebuild(() {
                      _sidebarWidth = (effectiveSidebar + dx).clamp(
                        kShellSidebarMinWidth,
                        kShellSidebarMaxWidth,
                      );
                    });
                  },
                  onReset: () =>
                      _rebuild(() => _sidebarWidth = kShellSidebarDefaultWidth),
                ),
            ],
            if (boundedWidth)
              Expanded(child: paddedMainArea)
            else
              paddedMainArea,
            if (showInspector) ...[
              UiResizableSash(
                key: const ValueKey('shell_inspector_sash'),
                semanticsIdentifier: 'key:shell-sash-inspector',
                label: 'Resize inspector',
                enabled: ctx.enabled,
                onDelta: (dx) {
                  _rebuild(() {
                    _inspectorWidth = (effectiveInspector - dx).clamp(
                      kShellInspectorMinWidth,
                      kShellInspectorMaxWidth,
                    );
                  });
                },
                onReset: () => _rebuild(
                  () => _inspectorWidth = kShellInspectorDefaultWidth,
                ),
              ),
              Container(
                key: const ValueKey('shell-inspector-pane'),
                width: effectiveInspector,
                padding: const EdgeInsets.fromLTRB(10, 10, 10, 10),
                decoration: BoxDecoration(
                  color: c.surfaceSunk,
                  border: Border(
                    left: BorderSide(color: c.borderHairline, width: 1),
                  ),
                ),
                child: scrollPane(
                  node.inspector!,
                  NodeRenderer.render(node.inspector!, inner),
                ),
              ),
            ],
          ],
        );

        final paddedPanes = isEdgeToEdge
            ? panesRow
            : Padding(
                padding: const EdgeInsets.fromLTRB(8, 6, 8, 8),
                child: panesRow,
              );

        if (node.toolbar == null) {
          if (sidebarToggle == null && inspectorToggle == null) {
            return paddedPanes;
          }
          final toggleStrip = Padding(
            padding: const EdgeInsets.fromLTRB(8, 6, 8, 0),
            child: Row(
              children: [?sidebarToggle, const Spacer(), ?inspectorToggle],
            ),
          );
          return Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            mainAxisSize: boundedHeight ? MainAxisSize.max : MainAxisSize.min,
            children: [
              toggleStrip,
              if (boundedHeight) Expanded(child: paddedPanes) else paddedPanes,
            ],
          );
        }

        final headerBar = Container(
          key: const ValueKey('shell-header-bar'),
          constraints: const BoxConstraints(minHeight: 40),
          padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            border: Border(bottom: BorderSide(color: c.borderHairline)),
          ),
          child: Row(
            mainAxisSize: boundedWidth ? MainAxisSize.max : MainAxisSize.min,
            children: [
              if (sidebarToggle != null) ...[
                sidebarToggle,
                const SizedBox(width: 6),
              ],
              if (node.toolbar != null)
                if (boundedWidth)
                  Expanded(child: NodeRenderer.render(node.toolbar!, inner))
                else
                  NodeRenderer.render(node.toolbar!, inner)
              else if (boundedWidth)
                const Spacer(),
              if (inspectorToggle != null) ...[
                const SizedBox(width: 6),
                inspectorToggle,
              ],
            ],
          ),
        );

        return Column(
          mainAxisSize: boundedHeight ? MainAxisSize.max : MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            headerBar,
            if (boundedHeight) Expanded(child: paddedPanes) else paddedPanes,
          ],
        );
  }
}
