import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import 'app_shell_view.dart';
import 'surface_nodes.dart';

import 'card_nodes.dart';
import 'canvas_view.dart';
import 'diff_view.dart';
import 'text_nodes.dart';
import 'node_common.dart' show keyedControl;
import 'brain_scene.dart';
import 'action_nodes.dart';

import 'data_nodes.dart';
import 'control_views.dart';

import 'layout_nodes.dart';

import 'chat_nodes.dart';

import 'feedback_nodes.dart';

import 'kanban_view.dart';

import 'neuron_ref.dart';
import 'pattern_nodes.dart';
import 'node_context.dart';

import 'stepper_view.dart';

import 'tree_view.dart';

import '../theme/wire_node_values.dart';

/// The one renderer: a published `DigitalBrain.UI.View` node tree to widgets.
abstract final class NodeRenderer {
  static const maxDepth = 48;

  /// True for a root node that manages its own vertical scrolling and fills its host box.
  static bool fills(Node root) => switch (root) {
    ConversationNode() => true,
    ChatThreadViewNode() => true,
    SplitPaneNode() => true,
    AppShellNode() => true,
    QueryTableViewNode() => true,
    BrainSceneNode() => true,
    CanvasViewNode() => true,
    MasterDetailNode() => true,
    WorkbenchPageNode() => true,
    WebBrowserNode() => true,
    NeuronRefNode(:final refKind, :final neuronType) => isFillingNeuronRefKind(
      refKind,
      neuronType: neuronType,
    ),
    CollectionNode(:final entries) =>
      entries.length >= kVirtualizedCollectionThreshold,
    RowNode(:final children) => children.any(fills),
    ColumnNode(:final children, :final extents) =>
      (extents != null && extents.any((e) => e > 0 && e <= 1)) ||
          (children.length <= 4 && children.where(fills).length == 1),
    SurfaceNode(:final surfaceKind, :final children) =>
      children.length == 1 &&
          isContainerSurfaceFillable(surfaceKind) &&
          fills(children.single),
    CardNode(:final children) => children.length == 1 && fills(children.single),
    _ => false,
  };

  /// Draws a whole view: its root node.
  static Widget view(AppView view, NodeContext ctx) => render(view.root, ctx);

  /// Test hook: returns a widget to draw in place of a node, or null to draw
  /// it as usual (the scenario driver's bite test blanks one node kind).
  @visibleForTesting
  static Widget? Function(Node node)? debugReplace;

  static Widget render(Node node, NodeContext ctx) {
    if (ctx.depth > maxDepth) return const _Unsupported();
    return keyedControl(
      keyOf(node),
      debugReplace?.call(node) ?? _draw(node, ctx),
    );
  }

  /// The wire `key` of the nodes whose generated model declares one (every such
  /// model is covered; `showcase_catalog_test.dart` fails when a new one is not).
  static String? keyOf(Node node) => switch (node) {
    AppShellNode(:final key) => key,
    AppTileNode(:final key) => key,
    ApprovalCardNode(:final key) => key,
    ButtonNode(:final key) => key,
    ButtonViewNode(:final key) => key,
    CanvasViewNode(:final key) => key,
    CheckBoxViewNode(:final key) => key,
    CodeDiffViewNode(:final key) => key,
    ExpanderViewNode(:final key) => key,
    TabStripViewNode(:final key) => key,
    ComboBoxViewNode(:final key) => key,
    FormViewNode(:final key) => key,
    ListBoxViewNode(:final key) => key,
    LiveChartViewNode(:final key) => key,
    ChatThreadViewNode(:final key) => key,
    QueryTableViewNode(:final key) => key,
    KanbanViewNode(:final key) => key,
    StepperViewNode(:final key) => key,
    TreeViewNode(:final key) => key,
    SliderViewNode(:final key) => key,
    ConversationNode(:final key) => key,
    FieldNode(:final key) => key,
    IconButtonNode(:final key) => key,
    InfoBarNode(:final key) => key,
    NavItemNode(:final key) => key,
    StatCardNode(:final key) => key,
    ToggleSwitchViewNode(:final key) => key,
    SettingsPageNode(:final key) => key,
    SettingsSectionNode(:final key) => key,
    SettingRowNode(:final key) => key,
    ThreadRowNode(:final key) => key,
    MasterDetailNode(:final key) => key,
    WorkbenchPageNode(:final key) => key,
    SearchBoxViewNode(:final key) => key,
    WebBrowserNode(:final key) => key,
    _ => null,
  };

  static Widget _draw(Node node, NodeContext ctx) {
    return switch (node) {
      ColumnNode() => renderColumn(node, ctx),
      RowNode() => renderRow(node, ctx),
      GridNode() => renderGrid(node, ctx),
      SplitPaneNode() => renderSplitPane(node, ctx),
      SurfaceNode() => renderSurface(node, ctx),
      DividerNode() => renderDivider(node, ctx),
      SpacerNode() => renderSpacer(node, ctx),
      CollectionNode() => renderCollection(node, ctx),
      HeadingNode() => renderHeading(node, ctx),
      TextNode() => renderText(node, ctx),
      MarkdownNode() => renderMarkdown(node, ctx),
      ImageNode() => renderImage(node, ctx),
      JsonTreeNode() => renderJsonTree(node, ctx),
      BadgeNode() => renderBadge(node, ctx),
      TagPillNode() => renderTagPill(node, ctx),
      KeyCapNode() => renderKeyCap(node, ctx),
      FieldNode() => renderField(node, ctx),
      IntentNode() => renderIntent(node, ctx),
      ProgressNode() => renderProgress(node, ctx),
      InfoBarNode() => renderInfoBar(node, ctx),
      ToastNode() => renderToast(node, ctx),
      CardNode() => renderCard(node, ctx),
      ButtonNode() => renderButton(node, ctx),
      IconButtonNode() => renderIconButton(node, ctx),
      DataTableNode() => renderDataTable(node, ctx),
      ChartNode() => renderChart(node, ctx),
      ApprovalCardNode() => renderApprovalCard(node, ctx),
      ChoiceCardNode() => renderChoiceCard(node, ctx),
      DraftCardNode() => renderDraftCard(node, ctx),
      RecordCardNode() => renderRecordCard(node, ctx),
      SecretCardNode() => renderSecretCard(node, ctx),
      JobCardNode() => renderJobCard(node, ctx),
      BrainSceneNode() => renderBrainScene(node, ctx),
      NeuronRefNode() => renderNeuronRef(node, ctx),
      AppShellNode() => renderAppShell(node, ctx),
      NavItemNode() => renderNavItem(node, ctx),
      StatCardNode() => renderStatCard(node, ctx),
      WebBrowserNode() => renderWebBrowser(node, ctx),
      ConversationNode() => renderConversation(node, ctx),
      ErrorLineNode() => renderErrorLine(node, ctx),
      EmptyStateNode() => renderEmptyState(node, ctx),
      MetricTileNode() => renderMetricTile(node, ctx),
      AppTileNode() => renderAppTile(node, ctx),
      DiffCardNode() => renderDiffCard(node, ctx),
      ButtonViewNode() => renderButtonView(node, ctx),
      CanvasViewNode() => renderCanvasView(node, ctx),
      CheckBoxViewNode() => renderCheckBoxView(node, ctx),
      CodeDiffViewNode() => renderCodeDiffView(node, ctx),
      ToggleSwitchViewNode() => renderToggleSwitchView(node, ctx),
      ExpanderViewNode() => renderExpanderView(node, ctx),
      TabStripViewNode() => renderTabStripView(node, ctx),
      ComboBoxViewNode() => renderComboBoxView(node, ctx),
      FormViewNode() => renderFormView(node, ctx),
      ListBoxViewNode() => renderListBoxView(node, ctx),
      LiveChartViewNode() => renderLiveChartView(node, ctx),
      ChatThreadViewNode() => renderChatThreadView(node, ctx),
      QueryTableViewNode() => renderQueryTableView(node, ctx),
      KanbanViewNode() => renderKanbanView(node, ctx),
      StepperViewNode() => renderStepperView(node, ctx),
      TreeViewNode() => renderTreeView(node, ctx),
      SliderViewNode() => renderSliderView(node, ctx),
      SearchBoxViewNode() => renderSearchBoxView(node, ctx),
      SettingsPageNode() => renderSettingsPage(node, ctx),
      SettingsSectionNode() => renderSettingsSection(node, ctx),
      SettingRowNode() => renderSettingRow(node, ctx),
      ThreadRowNode() => renderThreadRow(node, ctx),
      MasterDetailNode() => renderMasterDetail(node, ctx),
      WorkbenchPageNode() => renderWorkbenchPage(node, ctx),
      UnknownNode() => const _Unsupported(),
    };
  }
}

class _Unsupported extends StatelessWidget {
  const _Unsupported();
  @override
  Widget build(BuildContext context) =>
      const Text('This component cannot be displayed.');
}
