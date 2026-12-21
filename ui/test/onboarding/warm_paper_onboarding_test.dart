import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/onboarding/warm_paper_onboarding.dart';

OnboardingProbeData _fakeProbeData() => OnboardingProbeData.fromJson({
  'subscriptions': [
    {
      'providerId': 'claude-cli',
      'displayName': 'Claude Code',
      'detected': true,
      'detail': '~/.claude',
    },
    {'providerId': 'codex-cli', 'displayName': 'Codex CLI', 'detected': false},
  ],
  'hasLocalOllama': true,
  'configuredCloudKeys': ['OpenRouter'],
  'hardware': {
    'ramBytes': 68719476736,
    'vramBytes': 25769803776,
    'accelerators': ['CUDA'],
    'readinessTier': 'DedicatedGPU',
    'recommendedModelId': 'qwen2.5:14b',
    'recommendedFit': 'Good',
    'summary': 'RTX 4090 · 24 GB VRAM · Recommended qwen2.5:14b',
  },
});

void _testHardwareSchemaMapping() {
  final probe = _fakeProbeData();
  expect(probe.hardware.ramBytes, 68719476736);
  expect(probe.hardware.vramBytes, 25769803776);
  expect(probe.hardware.accelerators, ['CUDA']);
  expect(probe.hardware.readinessTier, 'DedicatedGPU');
  expect(probe.hardware.recommendedModelId, 'qwen2.5:14b');
  expect(probe.hardware.recommendedFit, 'Good');
  expect(probe.hardware.canRunLocal, isTrue);
  expect(
    probe.hardware.summary,
    'RTX 4090 · 24 GB VRAM · Recommended qwen2.5:14b',
  );
}

Future<void> _testProbeLoaded3CardFlow(WidgetTester tester) async {
  OnboardingResult? completed;
  await tester.pumpWidget(
    MaterialApp(
      home: WarmPaperOnboardingFlow(
        onComplete: (r) => completed = r,
        loadOnboardingProbe: () async => _fakeProbeData(),
      ),
    ),
  );
  await tester.pumpAndSettle();

  expect(find.text('STEP 1 OF 3 · CHOOSE YOUR BRAIN'), findsOneWidget);
  expect(find.textContaining('Claude Code'), findsOneWidget);
  expect(find.text('Ollama Ready'), findsOneWidget);
  expect(find.textContaining('RTX 4090'), findsOneWidget);

  await _advanceFromStep1ToComplete(tester);
  expect(completed?.brainChoice, OnboardingBrainChoice.subscriptionCli);
  expect(completed?.selectedProviderId, 'claude-cli');
}

Future<void> _advanceFromStep1ToComplete(WidgetTester tester) async {
  await tester.tap(find.byKey(const ValueKey('onboarding-brain-subscription')));
  await tester.pump();
  final btn0 = find.byKey(const ValueKey('onboarding-primary-btn-0'));
  await tester.ensureVisible(btn0);
  await tester.tap(btn0);
  await tester.pumpAndSettle();
  expect(find.text('STEP 2 OF 3 · 10S LIVE VOICE CHECK'), findsOneWidget);
  final btn1 = find.byKey(const ValueKey('onboarding-primary-btn-1'));
  await tester.ensureVisible(btn1);
  await tester.tap(btn1);
  await tester.pumpAndSettle();
  expect(find.text('STEP 3 OF 3 · READY'), findsOneWidget);
  final btn2 = find.byKey(const ValueKey('onboarding-primary-btn-2'));
  await tester.ensureVisible(btn2);
  await tester.tap(btn2);
  await tester.pump();
}

Future<void> _testOfflineFallback(WidgetTester tester) async {
  await tester.pumpWidget(
    MaterialApp(
      home: WarmPaperOnboardingFlow(
        onComplete: (_) {},
        loadOnboardingProbe: () =>
            Future<OnboardingProbeData>.error(StateError('offline')),
      ),
    ),
  );
  await tester.pumpAndSettle();

  expect(find.text('STEP 1 OF 3 · CHOOSE YOUR BRAIN'), findsOneWidget);
  expect(find.textContaining('Connect Claude Code, Codex CLI'), findsOneWidget);
  expect(find.textContaining('hardware check skipped'), findsOneWidget);
}

void main() {
  test(
    'OnboardingHardwareSummary matches HardwareFitSummaryDto wire schema',
    _testHardwareSchemaMapping,
  );
  testWidgets(
    '3-card onboarding renders detected subscriptions and hardware probe',
    _testProbeLoaded3CardFlow,
  );
  testWidgets(
    '3-card onboarding falls back gracefully when probe is offline',
    _testOfflineFallback,
  );
}
