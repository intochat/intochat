import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../components/workspace/ui_workspace_components.dart';
import '../../primitives/surfaces/resizable_sash.dart';
import 'split_pane_node.dart' show kCompactSplitPaneBreakpoint;
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../wire/wire.dart';
import '../node_context.dart';
import '../core/node_renderer.dart';
import '../core/window_status_scope.dart';
part 'app_shell_view_wide.dart';

const String _settingsShellKey = 'settings-shell';

const double kShellSidebarDefaultWidth = 256;
const double kShellSidebarMinWidth = 220;
const double kShellSidebarMaxWidth = 360;

const double kShellInspectorDefaultWidth = 320;
const double kShellInspectorMinWidth = 260;
const double kShellInspectorMaxWidth = 640;

Widget renderAppShell(AppShellNode node, NodeContext ctx) => Semantics(
  container: true,
  explicitChildNodes: true,
  label: controlNameOf(node.automationName, node.key, node.key),
  child: AppShellView(node: node, ctx: ctx),
);

class AppShellView extends StatefulWidget {
  const AppShellView({super.key, required this.node, required this.ctx});

  final AppShellNode node;
  final NodeContext ctx;

  @override
  State<AppShellView> createState() => _AppShellViewState();
}

class _AppShellViewState extends State<AppShellView> {
  double _sidebarWidth = kShellSidebarDefaultWidth;
  double _inspectorWidth = kShellInspectorDefaultWidth;
  bool _sidebarCollapsed = false;
  bool _inspectorCollapsed = false;
  WindowStatusScope? _windowScope;

  String? _settingsPageKey;
  bool _settingsShowBody = false;

  @override
  void didUpdateWidget(covariant AppShellView oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (widget.node.key != _settingsShellKey) return;
    final next = _firstSettingsPageKey(widget.node.body);
    if (_settingsPageKey != null && next != _settingsPageKey) {
      _settingsPageKey = next;
      _settingsShowBody = true;
    } else {
      _settingsPageKey ??= next;
    }
  }

  static String? _firstSettingsPageKey(Node? node) {
    if (node == null) return null;
    if (node is SettingsPageNode) return node.key;
    if (node is ColumnNode) {
      for (final child in node.children) {
        final key = _firstSettingsPageKey(child);
        if (key != null) return key;
      }
    }
    if (node is RowNode) {
      for (final child in node.children) {
        final key = _firstSettingsPageKey(child);
        if (key != null) return key;
      }
    }
    return null;
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    _windowScope = WindowStatusScope.maybeOf(context);
  }

  @override
  void dispose() {
    final scope = _windowScope;
    if (scope != null) {
      WidgetsBinding.instance.addPostFrameCallback(
        (_) => scope.onStatus(WindowAppStatus.none),
      );
    }
    super.dispose();
  }

  void _reportWindowStatus() {
    final scope = _windowScope;
    if (scope == null) return;
    final status = WindowAppStatus(
      status: widget.node.windowStatus,
      label: widget.node.windowStatusLabel,
      externalUrl: widget.node.externalUrl,
    );
    WidgetsBinding.instance.addPostFrameCallback((_) => scope.onStatus(status));
  }

  Widget _buildPaneToggle({
    required UiColors c,
    required String identifier,
    required String buttonKey,
    required IconData icon,
    required bool expanded,
    required String expandLabel,
    required String collapseLabel,
    required bool enabled,
    required VoidCallback onToggle,
  }) {
    final label = expanded ? collapseLabel : expandLabel;
    return Semantics(
      key: ValueKey(buttonKey),
      identifier: identifier,
      button: true,
      enabled: enabled,
      toggled: expanded,
      label: label,
      onTap: enabled ? onToggle : null,
      child: ExcludeSemantics(
        child: Tooltip(
          message: label,
          child: Material(
            color: Colors.transparent,
            child: InkWell(
              borderRadius: BorderRadius.circular(UiTokens.of(context).xs),
              onTap: enabled ? onToggle : null,
              child: Container(
                width: 28,
                height: 28,
                decoration: BoxDecoration(
                  color: expanded ? c.accentTint : Colors.transparent,
                  borderRadius: BorderRadius.circular(UiTokens.of(context).xs),
                  border: Border.all(
                    color: expanded
                        ? c.accent.withValues(alpha: 0.35)
                        : c.borderHairline,
                  ),
                ),
                child: Center(
                  child: Icon(
                    icon,
                    size: 14,
                    color: expanded ? c.accent : c.textMuted,
                  ),
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final node = widget.node;
    final ctx = widget.ctx;
    final inner = ctx.deeper();
    _reportWindowStatus();

    return LayoutBuilder(
      builder: (context, constraints) {
        final boundedHeight =
            constraints.hasBoundedHeight && constraints.maxHeight.isFinite;
        final boundedWidth =
            constraints.hasBoundedWidth && constraints.maxWidth.isFinite;
        final bodyWidget = NodeRenderer.render(node.body, inner);
        final bodyFills = NodeRenderer.fills(node.body);

        final compact =
            boundedWidth && constraints.maxWidth < kCompactSplitPaneBreakpoint;

        if (compact && node.key == _settingsShellKey && node.sidebar != null) {
          if (!_settingsShowBody) {
            final index = Container(
              padding: const EdgeInsets.all(8),
              decoration: BoxDecoration(
                color: c.surfaceSunk,
                borderRadius: BorderRadius.circular(UiTokens.of(context).card),
                border: Border.all(color: c.borderHairline),
              ),
              child: NodeRenderer.render(node.sidebar!, inner),
            );
            return Padding(
              padding: const EdgeInsets.fromLTRB(8, 6, 8, 10),
              child: boundedHeight
                  ? SingleChildScrollView(primary: false, child: index)
                  : index,
            );
          }
          final detail = Padding(
            padding: const EdgeInsets.fromLTRB(8, 0, 8, 10),
            child: bodyWidget,
          );
          return Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Padding(
                padding: const EdgeInsets.fromLTRB(4, 4, 8, 0),
                child: Row(
                  children: [
                    IconButton(
                      tooltip: 'All settings',
                      onPressed: () =>
                          setState(() => _settingsShowBody = false),
                      icon: const Icon(LucideIcons.chevronLeft, size: 18),
                    ),
                    Text(
                      'Settings',
                      style: UiType.textStyle(
                        15,
                        weight: FontWeight.w600,
                        color: c.textStrong,
                      ),
                    ),
                  ],
                ),
              ),
              if (boundedHeight)
                Expanded(
                  child: SingleChildScrollView(primary: false, child: detail),
                )
              else
                detail,
            ],
          );
        }

        if (compact) {
          final stacked = Padding(
            padding: const EdgeInsets.fromLTRB(8, 6, 8, 10),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: 8,
              children: [
                if (node.toolbar case final toolbar?)
                  NodeRenderer.render(toolbar, inner),
                if (node.sidebar case final sidebar?)
                  Container(
                    padding: const EdgeInsets.all(8),
                    decoration: BoxDecoration(
                      color: c.surfaceSunk,
                      borderRadius: BorderRadius.circular(
                        UiTokens.of(context).card,
                      ),
                      border: Border.all(color: c.borderHairline),
                    ),
                    child: NodeRenderer.render(sidebar, inner),
                  ),
                bodyWidget,
                if (node.inspector case final inspector?)
                  Container(
                    padding: const EdgeInsets.all(8),
                    decoration: BoxDecoration(
                      color: c.surfaceSunk,
                      borderRadius: BorderRadius.circular(
                        UiTokens.of(context).card,
                      ),
                      border: Border.all(color: c.borderHairline),
                    ),
                    child: NodeRenderer.render(inspector, inner),
                  ),
              ],
            ),
          );
          return boundedHeight
              ? SingleChildScrollView(primary: false, child: stacked)
              : stacked;
        }

        return _buildWideShell(
          context: context,
          c: c,
          node: node,
          inner: inner,
          constraints: constraints,
          boundedHeight: boundedHeight,
          boundedWidth: boundedWidth,
          bodyWidget: bodyWidget,
          bodyFills: bodyFills,
        );
      },
    );
  }

  void _rebuild(VoidCallback fn) => setState(fn);
}
