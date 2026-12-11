import 'dart:convert';
import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import 'flutter_driver.dart';

// Code-first Flutter scenario and UI Control Neuron tests: exercises the real
// ViewHost, NodeRenderer, ReplayHost, and FlutterDriver using typed in-memory
// views (and showcase_catalog.json) with zero committed static view JSON dumps.

PageViews _galleryPage({
  required String heading,
  required String childKey,
  required Map<String, dynamic> childProps,
  required Map<String, dynamic> childRoot,
  String? logEntry,
}) {
  return PageViews(
    {
      'title': 'UI Gallery',
      'acts': 'act',
      'root': {
        'kind': 'column',
        'gap': 12,
        'children': [
          {'kind': 'heading', 'value': heading, 'level': 1},
          {
            'kind': 'neuronRef',
            'refKind': 'child',
            'neuronUri': childKey,
            'props': childProps,
          },
          if (logEntry != null)
            {'kind': 'text', 'value': logEntry, 'tone': 'neutral'},
        ],
      },
    },
    {
      childKey: {'root': childRoot, 'acts': 'act'},
    },
  );
}

PageViews _initialGalleryPage() => PageViews(
  {
    'title': 'UI Gallery',
    'acts': 'act',
    'root': {
      'kind': 'column',
      'gap': 12,
      'children': [
        {'kind': 'heading', 'value': 'UI Gallery', 'level': 1},
        {
          'kind': 'neuronRef',
          'refKind': 'child',
          'neuronUri': 'nav',
          'props': {
            'items': [
              {'id': 'control.button', 'title': 'control.button'},
              {'id': 'checkBox', 'title': 'checkBox'},
              {'id': 'live-chart', 'title': 'live-chart'},
            ],
            'selectionMode': 'Single',
            'isEnabled': true,
            'automationName': 'Gallery pages',
          },
        },
      ],
    },
  },
  {
    'nav': {
      'root': {'kind': 'listBoxView', 'key': 'nav', 'selectedId': null},
      'acts': 'act',
    },
  },
);

UiScenario _selectAndActScenario({
  required String name,
  required String target,
  required String signal,
  required Map<String, Object?> args,
  required String expectedHeading,
  required String expectedAfterAct,
}) => UiScenario(name, 'gallery', [
  ScenarioStep({
    'step': 'act',
    'target': 'nav',
    'signal': 'control.select',
    'args': {'id': name},
  }),
  ScenarioStep({'step': 'expect', 'target': '.', 'contains': expectedHeading}),
  ScenarioStep({'step': 'expectShown', 'target': target}),
  ScenarioStep({
    'step': 'act',
    'target': target,
    'signal': signal,
    'args': args,
  }),
  ScenarioStep({'step': 'expect', 'target': '.', 'contains': expectedAfterAct}),
]);

void main() {
  final scenarios = UiScenario.readAll(
    File('test/scenarios/scenarios.json').readAsStringSync(),
  );
  final catalog = (jsonDecode(
    File('lib/src/generated/showcase_catalog.json').readAsStringSync(),
  ) as List).cast<Map<String, dynamic>>();

  test('scenarios.json holds the showcase scenarios', () {
    expect(scenarios, isNotEmpty);
    for (final scenario in scenarios) {
      expect(scenario.appId, 'gallery');
      expect(scenario.steps.first.kind, 'act');
      for (final step in scenario.steps) {
        expect(const {'act', 'expect', 'expectShown'}, contains(step.kind));
        if (step.kind == 'expect') expect(step.contains, isNotEmpty);
      }
    }
  });

  test('no static scenario view JSON dumps exist on disk', () {
    final viewsDir = Directory('test/scenarios/views');
    final files = viewsDir.existsSync()
        ? viewsDir
              .listSync(recursive: true)
              .whereType<File>()
              .where((f) => f.path.endsWith('.json'))
              .toList()
        : const <File>[];
    expect(files, isEmpty);
  });

  // Code-first verification of all 16 UI Control Neurons through ViewHost + NodeRenderer + FlutterDriver.
  const requiredControlNeurons = <String>[
    'control.button',
    'chatThread',
    'checkBox',
    'comboBox',
    'expander',
    'form',
    'kanban',
    'listBox',
    'liveChart',
    'queryTable',
    'searchBox',
    'slider',
    'stepper',
    'tabStrip',
    'toggleSwitch',
    'tree',
  ];

  test('showcase catalog covers all 16 server-side UI Control Neurons', () {
    final neuronKinds = {
      for (final entry in catalog)
        if (entry['isNeuron'] == true) entry['kind'] as String,
    };
    for (final kind in requiredControlNeurons) {
      expect(
        neuronKinds,
        contains(kind),
        reason:
            'UI Control Neuron "$kind" must remain in showcase_catalog.json',
      );
    }
  });

  for (final controlKind in requiredControlNeurons) {
    testWidgets(
      'code-first UI Control Neuron $controlKind renders via ViewHost and FlutterDriver',
      (tester) async {
        final entry = catalog.singleWhere(
          (item) => item['isNeuron'] == true && item['kind'] == controlKind,
        );
        final example = Map<String, dynamic>.from(
          (entry['examples'] as List).first as Map,
        );
        final props = example['props'] is Map
            ? Map<String, dynamic>.from(example['props'] as Map)
            : <String, dynamic>{};
        final root = Map<String, dynamic>.from(example)..remove('props');
        final key = (root['key'] as String?) ?? controlKind;

        final scenario = UiScenario('control.$controlKind', 'gallery', [
          ScenarioStep({
            'step': 'act',
            'target': 'nav',
            'signal': 'control.select',
            'args': {'id': controlKind},
          }),
          ScenarioStep({
            'step': 'expect',
            'target': '.',
            'contains': 'Control: $controlKind',
          }),
          ScenarioStep({'step': 'expectShown', 'target': key}),
        ]);

        final host = ReplayHost(scenario, {
          -1: _initialGalleryPage(),
          0: _galleryPage(
            heading: 'Control: $controlKind',
            childKey: key,
            childProps: props,
            childRoot: root,
          ),
        });

        final run = await runScenario(scenario, FlutterDriver(tester, host));
        expect(run.verdict!.passed, isTrue, reason: run.verdict!.reason);
        expect(host.sent, hasLength(1));
      },
    );
  }

  testWidgets('code-first control.button click updates state and log', (
    tester,
  ) async {
    final scenario = _selectAndActScenario(
      name: 'control.button',
      target: 'control.button',
      signal: 'control.click',
      args: const {},
      expectedHeading: 'Button Control',
      expectedAfterAct: 'control.clicked',
    );
    final buttonProps = {
      'label': 'Send',
      'tone': 'primary',
      'isEnabled': true,
      'automationName': 'Send',
    };
    final host = ReplayHost(scenario, {
      -1: _initialGalleryPage(),
      0: _galleryPage(
        heading: 'Button Control',
        childKey: 'control.button',
        childProps: buttonProps,
        childRoot: {
          'kind': 'buttonControlView',
          'key': 'control.button',
          'clickCount': 0,
        },
      ),
      3: _galleryPage(
        heading: 'Button Control',
        childKey: 'control.button',
        childProps: buttonProps,
        childRoot: {
          'kind': 'buttonControlView',
          'key': 'control.button',
          'clickCount': 1,
        },
        logEntry: 'control.button control.clicked {"key":"control.button"}',
      ),
    });

    final run = await runScenario(scenario, FlutterDriver(tester, host));
    expect(run.verdict!.passed, isTrue, reason: run.verdict!.reason);
    expect(host.sent, hasLength(2));
  });

  testWidgets('a scenario fails when its node kind draws nothing', (
    tester,
  ) async {
    final scenario = UiScenario('live-chart', 'gallery', [
      ScenarioStep({
        'step': 'act',
        'target': 'nav',
        'signal': 'control.select',
        'args': {'id': 'live-chart'},
      }),
      ScenarioStep({
        'step': 'expect',
        'target': 'live-chart',
        'contains': 'Live points',
      }),
    ]);
    final host = ReplayHost(scenario, {
      -1: _initialGalleryPage(),
      0: _galleryPage(
        heading: 'Live chart',
        childKey: 'live-chart',
        childProps: {
          'title': 'Live points',
          'chartType': 'line',
          'isEnabled': true,
          'automationName': 'Live points',
        },
        childRoot: {
          'kind': 'liveChartView',
          'key': 'live-chart',
          'points': [
            {'label': 'Mon', 'value': 12.0},
            {'label': 'Tue', 'value': 18.0},
          ],
        },
      ),
    });
    NodeRenderer.debugReplace = (node) =>
        node is LiveChartViewNode ? const SizedBox.shrink() : null;
    try {
      final run = await runScenario(scenario, FlutterDriver(tester, host));
      expect(run.verdict!.passed, isFalse);
      expect(
        run.verdict!.reason,
        contains('live-chart: expected "Live points"'),
      );
    } finally {
      NodeRenderer.debugReplace = null;
    }
  });

  testWidgets('a refused act names the mismatch', (tester) async {
    final scenario = scenarios.singleWhere((item) => item.name == 'checkBox');
    final wrong = UiScenario(scenario.name, scenario.appId, [
      ScenarioStep({
        ...scenario.steps.first.json,
        'args': {'id': 'other'},
      }),
    ]);
    final host = ReplayHost(scenario, {-1: _initialGalleryPage()});

    final run = await runScenario(wrong, FlutterDriver(tester, host));

    expect(run.verdict!.failedStep, 0);
    expect(run.verdict!.reason, contains('"args":{"id":"other"}'));
    expect(run.verdict!.reason, contains('"args":{"id":"checkBox"}'));
  });

  testWidgets('a target is not shown before the act that opens it', (
    tester,
  ) async {
    final scenario = scenarios.singleWhere((item) => item.name == 'checkBox');
    final early = UiScenario(scenario.name, scenario.appId, [
      ScenarioStep({'step': 'expectShown', 'target': 'checkBox'}),
    ]);
    final host = ReplayHost(scenario, {-1: _initialGalleryPage()});

    final run = await runScenario(early, FlutterDriver(tester, host));

    expect(run.verdict!.failedStep, 0);
  });
}
