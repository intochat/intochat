import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/workspace/memory/brain_observatory_models.dart';
import 'package:intochat_os_flutter_shell/workspace/memory/brain_observatory_view.dart';

const List<String> _flagshipPacks = <String>[
  'intochat/kp-core-reasoning',
  'intochat/kp-memory-graph',
  'intochat/kp-code-architecture',
  'intochat/kp-orleans-runtime',
  'intochat/kp-flutter-ui',
  'intochat/kp-security-guardrails',
  'intochat/kp-tool-orchestration',
  'intochat/kp-research-synthesis',
  'intochat/kp-incident-triage',
  'intochat/kp-self-evolution',
];

Map<String, dynamic> _certifiedE3Json() => <String, dynamic>{
  'brainId': 'brain-primary-01',
  'epochId': 'E_3',
  'compositeGiIqScore': 92.4,
  'knotCount': 1248,
  'edgeCount': 8940,
  'promotedRuleCount': 64,
  'metrics': <String, dynamic>{
    'm1TaskAccuracy': 94.2,
    'm4System1Offload': 88.5,
    'm6Recall': 93.1,
    'm7Inhibition': 91.8,
    'system1MedianMs': 0.4,
    'system1Tokens': 0,
  },
  'history': <Map<String, dynamic>>[
    <String, dynamic>{
      'epochId': 'E_0',
      'score': 61.5,
      'knotCount': 220,
      'edgeCount': 1120,
      'promotedRuleCount': 8,
    },
    <String, dynamic>{
      'epochId': 'E_1',
      'score': 74.8,
      'knotCount': 540,
      'edgeCount': 3210,
      'promotedRuleCount': 22,
    },
    <String, dynamic>{
      'epochId': 'E_2',
      'score': 85.2,
      'knotCount': 910,
      'edgeCount': 6100,
      'promotedRuleCount': 45,
    },
    <String, dynamic>{
      'epochId': 'E_3',
      'score': 92.4,
      'knotCount': 1248,
      'edgeCount': 8940,
      'promotedRuleCount': 64,
    },
  ],
  'installedKnowledgePacks': _flagshipPacks,
};

void main() {
  test('GiScorecardModel.fromJson parses certified E_3 scorecard', () {
    final model = GiScorecardModel.fromJson(_certifiedE3Json());

    expect(model.brainId, 'brain-primary-01');
    expect(model.epochId, 'E_3');
    expect(model.compositeGiIqScore, 92.4);
    expect(model.knotCount, 1248);
    expect(model.edgeCount, 8940);
    expect(model.promotedRuleCount, 64);
    expect(model.metrics.m1TaskAccuracy, 94.2);
    expect(model.metrics.m4System1Offload, 88.5);
    expect(model.metrics.m6Recall, 93.1);
    expect(model.metrics.m7Inhibition, 91.8);
    expect(model.history.length, 4);
    expect(model.history.map((GiEpochPoint e) => e.epochId), <String>[
      'E_0',
      'E_1',
      'E_2',
      'E_3',
    ]);
    expect(model.installedKnowledgePacks, _flagshipPacks);
  });

  Future<void> verifyAtSize(WidgetTester tester, Size size) async {
    tester.view.physicalSize = size;
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    final scorecard = GiScorecardModel.fromJson(_certifiedE3Json());
    await tester.pumpWidget(
      MaterialApp(
        theme: ThemeData(useMaterial3: true),
        home: Scaffold(body: BrainObservatoryView(scorecard: scorecard)),
      ),
    );
    await tester.pumpAndSettle();

    expect(tester.takeException(), isNull);
    expect(find.text('Brain & Memory Observatory'), findsOneWidget);
    expect(find.text('92.4 / 100'), findsNWidgets(2));
    expect(find.text('System-1 <1ms · 0 tokens'), findsOneWidget);

    for (final epoch in const <String>['E_0', 'E_1', 'E_2', 'E_3']) {
      expect(find.text(epoch), findsAtLeastNWidgets(1));
    }
    for (final packId in _flagshipPacks) {
      expect(find.text(packId), findsOneWidget);
    }
  }

  testWidgets('renders certified E_3 scorecard at desktop 1280x800', (
    WidgetTester tester,
  ) async {
    await verifyAtSize(tester, const Size(1280, 800));
  });

  testWidgets('renders certified E_3 scorecard at compact 390x844', (
    WidgetTester tester,
  ) async {
    await verifyAtSize(tester, const Size(390, 844));
  });
}
