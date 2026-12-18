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
  'pinModel': {
    'key': 'composer-model-default',
    'onSubmit': {
      'target': '.',
      'signal': 'control.selectModel',
      'args': {'default': true},
    },
  },
};

List<Map<String, dynamic>> _sampleModels({
  double? progressOnLocal,
  Map<String, double>? progress,
}) => [
  {
    'id': 'qwen3.5:4b',
    'label': 'Qwen 3.5 4B',
    'section': 'local',
    'icon': 'provider:ollama',
    'abilities': ['tools', 'vision'],
    'available': true,
    'note': null,
    'progress': progress?['qwen3.5:4b'] ?? progressOnLocal,
  },
  {
    'id': 'qwen2.5-coder:14b',
    'label': 'Qwen 2.5 Coder 14B',
    'section': 'local',
    'icon': 'provider:ollama',
    'abilities': ['tools'],
    'available': true,
    'note': null,
    'progress': progress?['qwen2.5-coder:14b'],
  },
  {
    'id': 'gemma4:e2b',
    'label': 'Gemma 4 E2B',
    'section': 'local',
    'icon': 'provider:ollama',
    'abilities': ['tools', 'vision'],
    'available': false,
    'note': progress?['gemma4:e2b'] != null
        ? 'Downloading ${(progress!['gemma4:e2b']! * 100).round()}%'
        : 'Install · 2.5 GB · Good',
    'progress': progress?['gemma4:e2b'],
  },
  {
    'id': 'huge-local:70b',
    'label': 'Huge Local 70B',
    'section': 'local',
    'icon': 'provider:ollama',
    'abilities': ['tools'],
    'available': false,
    'note': 'Too big for this device',
    'progress': null,
  },
  {
    'id': 'gpt-5.4',
    'label': 'GPT-5.4',
    'section': 'cloud',
    'icon': 'provider:openai',
    'abilities': ['tools', 'vision', 'reasoning'],
    'available': true,
    'note': null,
    'progress': null,
  },
  {
    'id': 'claude-opus-5',
    'label': 'Claude Opus 5',
    'section': 'cloud',
    'icon': 'provider:anthropic',
    'abilities': ['tools', 'vision', 'reasoning'],
    'available': false,
    'note': 'Add a key in API keys',
    'progress': null,
  },
];

Future<List<Map<String, dynamic>>> _pumpPicker(
  WidgetTester tester, {
  String activeModelId = 'qwen3.5:4b',
  String activeModelLabel = 'Qwen 3.5 4B',
  double? progressOnLocal,
  Map<String, double>? progress,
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
              'models': _sampleModels(
                progressOnLocal: progressOnLocal,
                progress: progress,
              ),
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
  double? progressOnLocal,
  Map<String, double>? progress,
}) async {
  final sent = await _pumpPicker(
    tester,
    activeModelId: activeModelId,
    activeModelLabel: activeModelLabel,
    progressOnLocal: progressOnLocal,
    progress: progress,
  );
  await tester.tap(find.byKey(const ValueKey('thread-header-model-pill')));
  await tester.pumpAndSettle();
  return sent;
}

void main() {
  testWidgets(
    'renders a calm status pill with Local badge for local models',
    (tester) async {
      await _pumpPicker(tester);

      final pill = find.byKey(const ValueKey('thread-header-model-pill'));
      expect(pill, findsOneWidget);
      expect(
        find.descendant(
          of: pill,
          matching: find.byKey(const ValueKey('model-pill-local-badge')),
        ),
        findsOneWidget,
      );
      expect(find.text('Qwen 3.5 4B'), findsOneWidget);
      expect(
        find.byKey(const ValueKey('model-pill-warning-icon')),
        findsNothing,
      );
    },
  );

  testWidgets('shows warning indicator when active model is unavailable', (
    tester,
  ) async {
    await _pumpPicker(
      tester,
      activeModelId: 'claude-opus-5',
      activeModelLabel: 'Claude Opus 5',
    );

    expect(
      find.byKey(const ValueKey('model-pill-warning-icon')),
      findsOneWidget,
    );
    expect(find.text('Claude Opus 5'), findsOneWidget);
  });

  testWidgets(
    'opens a 3-row quick sheet: Recommended, Installed Local Models, and Cloud / BYOK disclosure',
    (tester) async {
      await _openPicker(tester);

      // Row 1: Recommended (Auto: Local <2s else Spark)
      expect(
        find.byKey(const ValueKey('model-picker-recommended-row')),
        findsOneWidget,
      );
      expect(find.text('Recommended'), findsOneWidget);
      expect(find.text('Auto: Local <2s else Spark'), findsOneWidget);

      // Row 2: Installed Local Models
      expect(find.text('Installed Local Models'), findsOneWidget);
      expect(find.byKey(const ValueKey('model-row:qwen3.5:4b')), findsOneWidget);

      // Row 3: Cloud / BYOK collapsed by default behind quiet disclosure link
      expect(
        find.byKey(const ValueKey('model-picker-cloud-disclosure')),
        findsOneWidget,
      );
      expect(find.byKey(const ValueKey('model-row:gpt-5.4')), findsNothing);

      // Expanding Cloud / BYOK reveals cloud models
      await tester.tap(
        find.byKey(const ValueKey('model-picker-cloud-disclosure')),
      );
      await tester.pumpAndSettle();
      expect(find.byKey(const ValueKey('model-row:gpt-5.4')), findsOneWidget);
      expect(
        find.byKey(const ValueKey('model-row:claude-opus-5')),
        findsOneWidget,
      );
    },
  );

  testWidgets('tapping Recommended selects Spark/Auto in 1 click', (
    tester,
  ) async {
    final sent = await _openPicker(tester);

    await tester.tap(
      find.byKey(const ValueKey('model-picker-recommended-row')),
    );
    await tester.pumpAndSettle();

    expect(sent, hasLength(1));
    expect(sent.single['kind'], 'act');
    expect(sent.single['signal'], 'control.selectModel');
    expect(sent.single['value'], 'intochat/spark-free');
  });

  testWidgets('an unavailable row shows its reason and cannot be chosen', (
    tester,
  ) async {
    final sent = await _openPicker(tester);

    await tester.tap(
      find.byKey(const ValueKey('model-picker-cloud-disclosure')),
    );
    await tester.pumpAndSettle();

    final row = find.byKey(const ValueKey('model-row:claude-opus-5'));
    await tester.ensureVisible(row);
    await tester.pumpAndSettle();
    expect(find.text('Add a key in API keys'), findsOneWidget);
    await tester.tap(row);
    await tester.pumpAndSettle();

    expect(sent, isEmpty);
  });

  testWidgets(
    'choosing a Cloud / BYOK model activates composer-model and updates the pill',
    (tester) async {
      final sent = await _openPicker(tester);

      await tester.tap(
        find.byKey(const ValueKey('model-picker-cloud-disclosure')),
      );
      await tester.pumpAndSettle();

      final row = find.byKey(const ValueKey('model-row:gpt-5.4'));
      await tester.ensureVisible(row);
      await tester.pumpAndSettle();
      await tester.tap(row);
      await tester.pumpAndSettle();

      expect(sent, hasLength(1));
      expect(sent.single['kind'], 'act');
      expect(sent.single['signal'], 'control.selectModel');
      expect(sent.single['value'], 'gpt-5.4');
      expect(
        find.descendant(
          of: find.byKey(const ValueKey('thread-header-model-pill')),
          matching: find.text('GPT-5.4'),
        ),
        findsOneWidget,
      );
    },
  );

  testWidgets('the pin activates composer-model-default', (tester) async {
    final sent = await _openPicker(tester);

    await tester.tap(find.byKey(const ValueKey('model-pin:qwen2.5-coder:14b')));
    await tester.pumpAndSettle();

    expect(sent, hasLength(1));
    expect(sent.single['kind'], 'act');
    expect(sent.single['signal'], 'control.selectModel');
    expect(sent.single['args'], {'default': true});
    expect(sent.single['value'], 'qwen2.5-coder:14b');
  });

  testWidgets('a progress value draws a thin progress bar under the row', (
    tester,
  ) async {
    await _openPicker(tester, progressOnLocal: 0.45);

    final bar = find.descendant(
      of: find.byKey(const ValueKey('model-row:qwen3.5:4b')),
      matching: find.byType(LinearProgressIndicator),
    );
    expect(bar, findsOneWidget);
    expect(
      tester.widget<LinearProgressIndicator>(bar).value,
      closeTo(0.45, 0.001),
    );
  });

  testWidgets(
    'an installable row shows an install button that sends selectModel',
    (tester) async {
      final sent = await _openPicker(tester);

      final installButton = find.byKey(
        const ValueKey('model-install:gemma4:e2b'),
      );
      expect(installButton, findsOneWidget);
      await tester.tap(installButton);
      await tester.pumpAndSettle();

      expect(sent, hasLength(1));
      expect(sent.single['kind'], 'act');
      expect(sent.single['signal'], 'control.selectModel');
      expect(sent.single['value'], 'gemma4:e2b');
    },
  );

  testWidgets(
    'a too big model row shows no install button and cannot be chosen',
    (tester) async {
      final sent = await _openPicker(tester);

      expect(
        find.byKey(const ValueKey('model-install:huge-local:70b')),
        findsNothing,
      );
      expect(find.text('Too big for this device'), findsOneWidget);
      await tester.tap(find.byKey(const ValueKey('model-row:huge-local:70b')));
      await tester.pumpAndSettle();

      expect(sent, isEmpty);
    },
  );

  testWidgets(
    'tapping a locked BYOK row opens 1-click inline API key entry and saves + selects the model',
    (tester) async {
      String? savedProvider;
      String? savedKey;
      String? selectedModel;
      var openedVault = false;

      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.intochat(Brightness.dark),
          home: Scaffold(
            body: Center(
              child: ModelPickerButton(
                key: const ValueKey('test-inline-byok-pill'),
                models: [
                  ModelChoice.fromJson({
                    'id': 'claude-opus-5',
                    'label': 'Claude Opus 5',
                    'section': 'cloud',
                    'icon': 'provider:anthropic',
                    'available': false,
                    'note': 'Add a key in API keys',
                  }),
                ],
                onSelect: (id) => selectedModel = id,
                onSaveProviderKey: (provider, key) async {
                  savedProvider = provider;
                  savedKey = key;
                },
                onOpenApiKeys: () => openedVault = true,
              ),
            ),
          ),
        ),
      );

      await tester.tap(find.byKey(const ValueKey('test-inline-byok-pill')));
      await tester.pumpAndSettle();

      expect(
        find.text('Add a key in API keys · Click to add →'),
        findsOneWidget,
      );
      expect(find.text('Manage Vault & API keys'), findsOneWidget);

      await tester.tap(find.byKey(const ValueKey('model-row:claude-opus-5')));
      await tester.pumpAndSettle();

      expect(find.text('Unlock Claude Opus 5'), findsOneWidget);
      await tester.enterText(
        find.byKey(const ValueKey('model-picker-inline-key-input')),
        'sk-ant-test-12345',
      );
      await tester.tap(find.byKey(const ValueKey('model-picker-save-key-btn')));
      await tester.pumpAndSettle();

      expect(savedProvider, 'anthropic');
      expect(savedKey, 'sk-ant-test-12345');
      expect(selectedModel, 'claude-opus-5');
      expect(openedVault, isFalse);
    },
  );
}
