// This is a generated file - do not edit.
//
// Generated from the control neurons by DartCommandsFacts (IntoChat.OS.Architecture.Tests.Unit).

import '../nodes/node_context.dart';

/// Sends `AddNode` to the `canvas` neuron at [address].
Future<ActivationOutcome> actCanvasAddNode(
  NodeContext ctx,
  String address, {
  required String id,
  required String shape,
  required String label,
  required double x,
  required double y,
  required double width,
  required double height,
  required String? color,
}) => ctx.act(address, 'control.addNode', {
  'id': id,
  'shape': shape,
  'label': label,
  'x': x,
  'y': y,
  'width': width,
  'height': height,
  'color': color,
});

/// Sends `Clear` to the `canvas` neuron at [address].
Future<ActivationOutcome> actCanvasClear(NodeContext ctx, String address) =>
    ctx.act(address, 'control.clear', {});

/// Sends `ConnectEdge` to the `canvas` neuron at [address].
Future<ActivationOutcome> actCanvasConnectEdge(
  NodeContext ctx,
  String address, {
  required String id,
  required String fromNodeId,
  required String toNodeId,
  required String? label,
  required bool directed,
}) => ctx.act(address, 'control.connectEdge', {
  'id': id,
  'fromNodeId': fromNodeId,
  'toNodeId': toNodeId,
  'label': label,
  'directed': directed,
});

/// Sends `ImportMermaid` to the `canvas` neuron at [address].
Future<ActivationOutcome> actCanvasImportMermaid(
  NodeContext ctx,
  String address, {
  required String mermaidSource,
}) =>
    ctx.act(address, 'control.importMermaid', {'mermaidSource': mermaidSource});

/// Sends `Select` to the `canvas` neuron at [address].
Future<ActivationOutcome> actCanvasSelect(
  NodeContext ctx,
  String address, {
  required String id,
}) => ctx.act(address, 'control.select', {'id': id});

/// Sends `SyncCanvas` to the `canvas` neuron at [address].
Future<ActivationOutcome> actCanvasSyncCanvas(
  NodeContext ctx,
  String address, {
  required String markdraw,
  required int? revision,
}) => ctx.act(address, 'canvas.sync', {
  'markdraw': markdraw,
  'revision': revision,
});

/// Sends `UpdateElement` to the `canvas` neuron at [address].
Future<ActivationOutcome> actCanvasUpdateElement(
  NodeContext ctx,
  String address, {
  required String id,
  required double? x,
  required double? y,
  required String? label,
  required int? expectedRevision,
}) => ctx.act(address, 'control.updateElement', {
  'id': id,
  'x': x,
  'y': y,
  'label': label,
  'expectedRevision': expectedRevision,
});

/// Sends `AppendMessage` to the `chatThread` neuron at [address].
Future<ActivationOutcome> actChatThreadAppendMessage(
  NodeContext ctx,
  String address, {
  required Map<String, Object?> message,
}) => ctx.act(address, 'control.appendMessage', {'message': message});

/// Sends `ClearContext` to the `chatThread` neuron at [address].
Future<ActivationOutcome> actChatThreadClearContext(
  NodeContext ctx,
  String address,
) => ctx.act(address, 'control.clearContext', {});

/// Sends `ImportMessages` to the `chatThread` neuron at [address].
Future<ActivationOutcome> actChatThreadImportMessages(
  NodeContext ctx,
  String address, {
  required List<Map<String, Object?>> messages,
  required bool replace,
}) => ctx.act(address, 'control.importMessages', {
  'messages': messages,
  'replace': replace,
});

/// Sends `Retry` to the `chatThread` neuron at [address].
Future<ActivationOutcome> actChatThreadRetry(
  NodeContext ctx,
  String address, {
  required String id,
}) => ctx.act(address, 'control.retry', {'id': id});

/// Sends `SelectModel` to the `chatThread` neuron at [address].
Future<ActivationOutcome> actChatThreadSelectModel(
  NodeContext ctx,
  String address, {
  required String? value,
  required bool defaultValue,
}) => ctx.act(address, 'control.selectModel', {
  'value': value,
  'default': defaultValue,
});

/// Sends `Stop` to the `chatThread` neuron at [address].
Future<ActivationOutcome> actChatThreadStop(NodeContext ctx, String address) =>
    ctx.act(address, 'control.stop', {});

/// Sends `SubmitText` to the `chatThread` neuron at [address].
Future<ActivationOutcome> actChatThreadSubmitText(
  NodeContext ctx,
  String address, {
  required String? value,
}) => ctx.act(address, 'control.submitText', {'value': value});

/// Sends `UpdateMessage` to the `chatThread` neuron at [address].
Future<ActivationOutcome> actChatThreadUpdateMessage(
  NodeContext ctx,
  String address, {
  required String id,
  required Map<String, Object?> patch,
}) => ctx.act(address, 'control.updateMessage', {'id': id, 'patch': patch});

/// Sends `SetChecked` to the `checkBox` neuron at [address].
Future<ActivationOutcome> actCheckBoxSetChecked(
  NodeContext ctx,
  String address, {
  required bool isOn,
}) => ctx.act(address, 'control.setChecked', {'isOn': isOn});

/// Sends `AddInlineComment` to the `codeDiff` neuron at [address].
Future<ActivationOutcome> actDiffAddInlineComment(
  NodeContext ctx,
  String address, {
  required String filePath,
  required int lineNumber,
  required String author,
  required String body,
}) => ctx.act(address, 'control.addInlineComment', {
  'filePath': filePath,
  'lineNumber': lineNumber,
  'author': author,
  'body': body,
});

/// Sends `SetDiff` to the `codeDiff` neuron at [address].
Future<ActivationOutcome> actDiffSetDiff(
  NodeContext ctx,
  String address, {
  required List<Map<String, Object?>> files,
  required int reviewRound,
  required int maxRounds,
  required String verdict,
}) => ctx.act(address, 'control.setDiff', {
  'files': files,
  'reviewRound': reviewRound,
  'maxRounds': maxRounds,
  'verdict': verdict,
});

/// Sends `Select` to the `comboBox` neuron at [address].
Future<ActivationOutcome> actComboBoxSelect(
  NodeContext ctx,
  String address, {
  required String id,
}) => ctx.act(address, 'control.select', {'id': id});

/// Sends `Click` to the `control.button` neuron at [address].
Future<ActivationOutcome> actButtonClick(NodeContext ctx, String address) =>
    ctx.act(address, 'control.click', {});

/// Sends `Expand` to the `expander` neuron at [address].
Future<ActivationOutcome> actExpanderExpand(
  NodeContext ctx,
  String address, {
  required bool isExpanded,
}) => ctx.act(address, 'control.expand', {'isExpanded': isExpanded});

/// Sends `Submit` to the `form` neuron at [address].
Future<ActivationOutcome> actFormSubmit(
  NodeContext ctx,
  String address, {
  required Map<String, String> values,
  required Map<String, String> secretRefs,
}) => ctx.act(address, 'control.submit', {
  'values': values,
  'secretRefs': secretRefs,
});

/// Sends `MoveCard` to the `kanban` neuron at [address].
Future<ActivationOutcome> actKanbanMoveCard(
  NodeContext ctx,
  String address, {
  required String cardId,
  required String columnId,
  required int index,
}) => ctx.act(address, 'control.moveCard', {
  'cardId': cardId,
  'columnId': columnId,
  'index': index,
});

/// Sends `Select` to the `kanban` neuron at [address].
Future<ActivationOutcome> actKanbanSelect(
  NodeContext ctx,
  String address, {
  required String id,
}) => ctx.act(address, 'control.select', {'id': id});

/// Sends `Select` to the `listBox` neuron at [address].
Future<ActivationOutcome> actListBoxSelect(
  NodeContext ctx,
  String address, {
  required String id,
}) => ctx.act(address, 'control.select', {'id': id});

/// Sends `Append` to the `liveChart` neuron at [address].
Future<ActivationOutcome> actLiveChartAppend(
  NodeContext ctx,
  String address, {
  required Map<String, Object?> point,
}) => ctx.act(address, 'control.append', {'point': point});

/// Sends `Replace` to the `liveChart` neuron at [address].
Future<ActivationOutcome> actLiveChartReplace(
  NodeContext ctx,
  String address, {
  required List<Map<String, Object?>> points,
}) => ctx.act(address, 'control.replace', {'points': points});

/// Sends `Filter` to the `queryTable` neuron at [address].
Future<ActivationOutcome> actQueryTableFilter(
  NodeContext ctx,
  String address, {
  required String text,
}) => ctx.act(address, 'control.filter', {'text': text});

/// Sends `Page` to the `queryTable` neuron at [address].
Future<ActivationOutcome> actQueryTablePage(
  NodeContext ctx,
  String address, {
  required int number,
}) => ctx.act(address, 'control.page', {'number': number});

/// Sends `SelectRow` to the `queryTable` neuron at [address].
Future<ActivationOutcome> actQueryTableSelectRow(
  NodeContext ctx,
  String address, {
  required String rowId,
}) => ctx.act(address, 'control.selectRow', {'rowId': rowId});

/// Sends `Sort` to the `queryTable` neuron at [address].
Future<ActivationOutcome> actQueryTableSort(
  NodeContext ctx,
  String address, {
  required String column,
}) => ctx.act(address, 'control.sort', {'column': column});

/// Sends `Search` to the `searchBox` neuron at [address].
Future<ActivationOutcome> actSearchBoxSearch(
  NodeContext ctx,
  String address, {
  required String value,
}) => ctx.act(address, 'control.search', {'value': value});

/// Sends `SetValue` to the `slider` neuron at [address].
Future<ActivationOutcome> actSliderSetValue(
  NodeContext ctx,
  String address, {
  required double value,
}) => ctx.act(address, 'control.setValue', {'value': value});

/// Sends `Select` to the `stepper` neuron at [address].
Future<ActivationOutcome> actStepperSelect(
  NodeContext ctx,
  String address, {
  required String id,
}) => ctx.act(address, 'control.select', {'id': id});

/// Sends `Select` to the `tabStrip` neuron at [address].
Future<ActivationOutcome> actTabStripSelect(
  NodeContext ctx,
  String address, {
  required String id,
}) => ctx.act(address, 'control.select', {'id': id});

/// Sends `SetChecked` to the `toggleSwitch` neuron at [address].
Future<ActivationOutcome> actToggleSwitchSetChecked(
  NodeContext ctx,
  String address, {
  required bool isOn,
}) => ctx.act(address, 'control.setChecked', {'isOn': isOn});

/// Sends `ExpandNode` to the `tree` neuron at [address].
Future<ActivationOutcome> actTreeExpandNode(
  NodeContext ctx,
  String address, {
  required String id,
  required bool isExpanded,
}) => ctx.act(address, 'control.expandNode', {
  'id': id,
  'isExpanded': isExpanded,
});

/// Sends `Select` to the `tree` neuron at [address].
Future<ActivationOutcome> actTreeSelect(
  NodeContext ctx,
  String address, {
  required String id,
}) => ctx.act(address, 'control.select', {'id': id});
