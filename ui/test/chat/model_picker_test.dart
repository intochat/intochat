import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

final _thread = <String, dynamic>{
  'kind': 'chatThreadView',
  'key': 'conversation',
  'messages': [
    {'id': 'u1', 'role': 'user', 'text': 'Hello'},
    {'id': 'a1', 'role': 'assistant', 'text': 'Hi there.'},
  ],
  'composer': {
    'key': 'composer',
    'onSubmit': {'target': '.', 'signal': 'control.submitText'},
  },
  'selectModel': {
    'key': 'composer-model',
    'onSubmit': {'target': '.', 'signal': 'control.selectModel'},
  },
};

List<Map<String, dynamic>> _sampleModels() => [
  {
    'id': 'qwen3.5:4b',
    'label': 'Qwen 3.5 4B',
    'section': 'local',
    'icon': 'provider:ollama',
    'abilities': ['tools', 'vision'],
    'available': true,
    'note': null,
  },
  {
    'id': 'qwen2.5-coder:14b',
    'label': 'Qwen 2.5 Coder 14B',
    'section': 'local',
    'icon': 'provider:ollama',
    'abilities': ['tools'],
    'available': true,
    'note': null,
  },
  {
    'id': 'gemma4:e2b',
    'label': 'Gemma 4 E2B',
    'section': 'local',
    'icon': 'provider:ollama',
    'abilities': ['tools', 'vision'],
    'available': false,
    'note': 'Install · 2.5 GB · Good',
  },
  {
    'id': 'gpt-5.4',
    'label': 'GPT-5.4',
    'section': 'cloud',
    'icon': 'provider:openai',
    'abilities': ['tools', 'vision', 'reasoning'],
    'available': true,
    'note': null,
  },
  {
    'id': 'claude-opus-5',
    'label': 'Claude Opus 5',
    'section': 'cloud',
    'icon': 'provider:anthropic',
    'abilities': ['tools', 'vision', 'reasoning'],
    'available': false,
    'note': 'Add a key in API keys',
  },
];

Future<List<Map<String, dynamic>>> _pumpPicker(
  WidgetTester tester, {
  String activeModelId = 'qwen3.5:4b',
  String activeModelLabel = 'Qwen 3.5 4B',
}) async {
  tester.view.physicalSize = const Size(1200, 800);
  tester.view.devicePixelRatio = 1.0;
  addTearDown(tester.view.resetPhysicalSize);
  addTearDown(tester.view.resetDevicePixelRatio);

  final sent = <Map<String, dynamic>>[];
  await tester.pumpWidget(
    MaterialApp(
      theme: UiTheme.intochat(Brightness.dark),
      home: Scaffold(
        body: NodeRenderer.render(
          Node.fromJson(_thread),
          NodeContext(
            view: 'local/apps/ino/children/conversation',
            generation: 3,
            actNeuron: 'local/apps/ino',
            childPath: 'conversation',
            childProps: {
              'placeholder': 'Ask anything.',
              'activeModelId': activeModelId,
              'activeModelLabel': activeModelLabel,
              'activeProviderIcon': 'provider:ollama',
              'models': _sampleModels(),
            },
            send: (event) async {
              sent.add(event.toJson());
              return {'delivered': true};
            },
          ),
        ),
      ),
    ),
  );
  await tester.pumpAndSettle();
  return sent;
}

Future<List<Map<String, dynamic>>> _openPicker(
  WidgetTester tester, {
  String activeModelId = 'qwen3.5:4b',
  String activeModelLabel = 'Qwen 3.5 4B',
}) async {
  final sent = await _pumpPicker(
    tester,
    activeModelId: activeModelId,
    activeModelLabel: activeModelLabel,
  );
  await tester.tap(find.byType(ModelPickerButton));
  await tester.pumpAndSettle();
  return sent;
}

void main() {
  testWidgets('renders active model pill without warning when available', (
    tester,
  ) async {
    await _pumpPicker(tester);

    expect(find.byType(ModelPickerButton), findsOneWidget);
    expect(find.text('Qwen 3.5 4B'), findsOneWidget);
    expect(find.byIcon(LucideIcons.sparkles), findsOneWidget);
    expect(find.byIcon(LucideIcons.triangleAlert), findsNothing);
  });

  testWidgets('shows warning icon when active model is unavailable', (
    tester,
  ) async {
    await _pumpPicker(
      tester,
      activeModelId: 'claude-opus-5',
      activeModelLabel: 'Claude Opus 5',
    );

    expect(find.byIcon(LucideIcons.triangleAlert), findsOneWidget);
    expect(find.text('Claude Opus 5'), findsOneWidget);
  });

  testWidgets('opens menu listing local and cloud models', (tester) async {
    await _openPicker(tester);

    expect(
      find.byKey(const ValueKey('model-choice:qwen3.5:4b')),
      findsOneWidget,
    );
    expect(find.byKey(const ValueKey('model-choice:gpt-5.4')), findsOneWidget);
    expect(
      find.byKey(const ValueKey('model-choice:claude-opus-5')),
      findsOneWidget,
    );
  });

  testWidgets('unavailable model menu item cannot be chosen', (tester) async {
    final sent = await _openPicker(tester);

    final unavailableItem = tester.widget<MenuItemButton>(
      find.byKey(const ValueKey('model-choice:claude-opus-5')),
    );
    expect(unavailableItem.onPressed, isNull);

    await tester.tap(
      find.byKey(const ValueKey('model-choice:claude-opus-5')),
      warnIfMissed: false,
    );
    await tester.pumpAndSettle();

    expect(sent, isEmpty);
  });

  testWidgets('choosing an available model activates control.selectModel', (
    tester,
  ) async {
    final sent = await _openPicker(tester);

    await tester.tap(find.byKey(const ValueKey('model-choice:gpt-5.4')));
    await tester.pumpAndSettle();

    expect(sent, hasLength(1));
    expect(sent.single['kind'], 'act');
    expect(sent.single['signal'], 'control.selectModel');
    expect(sent.single['args'], {'modelId': 'gpt-5.4'});
  });

  testWidgets('empty model list offers Configure AI providers callback', (
    tester,
  ) async {
    var opened = false;
    await tester.pumpWidget(
      MaterialApp(
        theme: UiTheme.intochat(Brightness.dark),
        home: Scaffold(
          body: Center(
            child: ModelPickerButton(
              models: const [],
              onOpenApiKeys: () => opened = true,
            ),
          ),
        ),
      ),
    );

    await tester.tap(find.byType(ModelPickerButton));
    await tester.pumpAndSettle();

    expect(find.text('Configure AI providers…'), findsOneWidget);
    await tester.tap(find.text('Configure AI providers…'));
    await tester.pumpAndSettle();
    expect(opened, isTrue);
  });
}
