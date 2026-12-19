import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

/// Concise typed builders & widget test pump harness for SDUI [Node] trees.
/// Replaces hand-written untyped `Map<String, dynamic>` JSON literals in widget tests
/// with compile-time checked Dart constructors on the generated `node_models.dart` classes.
abstract final class TestNodes {
  static Command cmd(
    String signal, {
    String target = '.',
    Object? args,
    Object? props,
  }) => Command(target: target, signal: signal, args: args, props: props);

  static ColumnNode column(
    List<Node> children, {
    double gap = 12,
    double padding = 0,
    List<double>? extents,
  }) => ColumnNode(
    children: children,
    gap: gap,
    padding: padding,
    extents: extents,
  );

  static RowNode row(
    List<Node> children, {
    double gap = 8,
    double padding = 0,
    List<double>? extents,
  }) =>
      RowNode(children: children, gap: gap, padding: padding, extents: extents);

  static HeadingNode heading(String value, {int level = 2, String? subtitle}) =>
      HeadingNode(value: value, level: level, subtitle: subtitle);

  static TextNode text(
    String value, {
    String tone = 'neutral',
    bool tabular = false,
    bool mono = false,
    double? size,
  }) => TextNode(
    value: value,
    tone: tone,
    tabular: tabular,
    mono: mono,
    size: size,
  );

  static ButtonNode button(
    String key,
    String label, {
    Command? command,
    IntentNode? intent,
    bool enabled = true,
    String tone = 'neutral',
    String? tooltip,
    bool visible = true,
    String automationName = '',
    Object? style,
    String? icon,
    bool small = false,
    ButtonVariant? variant,
    ControlSize? size,
    bool loading = false,
    Node? leading,
    Node? trailing,
  }) => ButtonNode(
    key: key,
    label: label,
    command: command,
    intent: intent,
    enabled: enabled,
    tone: tone,
    tooltip: tooltip,
    visible: visible,
    automationName: automationName,
    style: style,
    icon: icon,
    small: small,
    variant: variant,
    size: size,
    loading: loading,
    leading: leading,
    trailing: trailing,
  );

  static FieldNode field(
    String key, {
    String? name,
    FieldKind fieldKind = FieldKind.text,
    String? placeholder,
    Command? onSubmit,
    String automationName = '',
  }) => FieldNode(
    key: key,
    name: name ?? key,
    fieldKind: fieldKind,
    placeholder: placeholder,
    onSubmit: onSubmit,
    automationName: automationName,
  );

  static SpacerNode spacer([double size = 0]) => SpacerNode(size: size);

  static CardNode card({
    String title = '',
    String body = '',
    List<Node> children = const [],
    Node? header,
    Node? footer,
    Object? style,
  }) => CardNode(
    title: title,
    body: body,
    children: children,
    header: header,
    footer: footer,
    style: style,
  );

  static SurfaceNode surface(
    String surfaceKind, {
    String? title,
    String? subtitle,
    double padding = 16,
    List<Node> children = const [],
    Object? style,
  }) => SurfaceNode(
    surfaceKind: surfaceKind,
    title: title,
    subtitle: subtitle,
    padding: padding,
    children: children,
    style: style,
  );
}

/// Captured UI actions emitted while pumping a [Node] inside [NodeTestPump.pumpTypedNode].
final class CapturedNodeActions {
  final List<UiAction> all = <UiAction>[];

  List<Map<String, dynamic>> get asJson => [
    for (final action in all) action.toJson(),
  ];

  bool get isEmpty => all.isEmpty;

  UiAction get single => all.single;
}

extension NodeTestPump on WidgetTester {
  /// Pumps a strongly-typed [Node] tree inside [ViewHost] + [UiTheme.intochat]
  /// without round-tripping untyped JSON maps by hand.
  Future<CapturedNodeActions> pumpTypedNode(
    Node root, {
    String viewName = 'local/apps/sample/view',
    String title = 'Sample',
    int generation = 1,
    Brightness brightness = Brightness.light,
    Size surfaceSize = const Size(1280, 800),
    Object? Function(UiAction action)? onReply,
  }) async {
    view.physicalSize = surfaceSize;
    view.devicePixelRatio = 1.0;
    addTearDown(() {
      view.resetPhysicalSize();
      view.resetDevicePixelRatio();
    });

    final captured = CapturedNodeActions();
    final payload = PublishedViewPayload(
      generation: generation,
      view: AppView(title: title, root: root),
    );

    await pumpWidget(
      MaterialApp(
        theme: UiTheme.intochat(brightness),
        home: Scaffold(
          body: SizedBox(
            width: surfaceSize.width,
            height: surfaceSize.height,
            child: ViewHost(
              kind: 'view',
              name: viewName,
              overrides: ViewHostOverrides(
                knowsApp: (_) => false,
                load: (_, _) async => payload,
                watch: (_, _) => const Stream<void>.empty(),
                onAction: (action) async {
                  captured.all.add(action);
                  return onReply?.call(action);
                },
              ),
            ),
          ),
        ),
      ),
    );
    await pumpAndSettle();
    return captured;
  }
}
