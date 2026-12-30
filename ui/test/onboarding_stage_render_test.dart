import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_text_box.dart';
import 'package:intochat_os_flutter_shell/runtime/host/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/shell/companion_stage_bridge.dart';
import 'package:intochat_os_flutter_shell/shell/floating_companion_screen.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

void main() {
  testWidgets(
    'IcStepFlow + IcMascotStage Step 1 (Carousel) renders with zero layout errors or overlaps',
    (tester) async {
      tester.view.physicalSize = const Size(1280, 800);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);

      final node = UiNode.parse({
        'kind': 'stepFlow',
        'key': 'stepflow:onboarding',
        'currentStep': 1,
        'totalSteps': 4,
        'stepLabel': 'Step 1 of 4',
        'footerNote': '100% private · local-first',
        'topAction': {
          'kind': 'button',
          'key': 'btn:skip',
          'label': 'Skip for now',
          'variant': 'Ghost',
        },
        'nextAction': {
          'kind': 'button',
          'key': 'btn:next',
          'label': 'Continue →',
          'variant': 'Primary',
        },
        'content': {
          'kind': 'column',
          'align': 'center',
          'gap': 18,
          'children': [
            {
              'kind': 'heading',
              'value': 'Welcome to IntoChat',
              'level': 1,
              'subtitle': 'Choose your living companion and give them a name.',
            },
            {
              'kind': 'mascotStage',
              'key': 'mascot:ino',
              'activeMascotId': 'ino',
              'lottieAsset': 'assets/lottie/mascots/ino/ino.lottie',
              'prevLottieAsset': 'assets/lottie/mascots/vex/vex.lottie',
              'nextLottieAsset': 'assets/lottie/mascots/sizzy/sizzy.lottie',
              'caption': 'Ino · Orbital guide · calm & focused',
              'totalItems': 10,
              'activeIndex': 0,
              'onPrev': {'target': '.', 'signal': 'onboarding.step-mascot'},
              'onNext': {'target': '.', 'signal': 'onboarding.step-mascot'},
            },
            {
              'kind': 'grid',
              'columns': 2,
              'gap': 12,
              'children': [
                {
                  'kind': 'textBox',
                  'key': 'textbox:companion-name',
                  'label': 'Companion Name',
                  'value': 'Ino',
                },
                {
                  'kind': 'textBox',
                  'key': 'textbox:owner-name',
                  'label': 'Your Name',
                  'value': 'Owner',
                },
              ],
            },
          ],
        },
      });

      await tester.pumpWidget(
        IcRootApp(
          themeController: IcThemeController(),
          home: SizedBox.expand(
            child: IcViewHost(node: node, onDispatch: (_) {}),
          ),
        ),
      );
      await tester.pump();

      expect(tester.takeException(), isNull);
      final topRect = tester.getRect(find.text('Step 1 of 4'));
      final headingRect = tester.getRect(find.text('Welcome to IntoChat'));
      final nextRect = tester.getRect(find.text('Continue →'));

      expect(topRect.bottom, lessThan(headingRect.top));
      expect(headingRect.bottom, lessThan(nextRect.top));
      expect(nextRect.right, greaterThan(900));
      expect(find.byType(IcTextBox), findsNWidgets(2));
      expect(find.byType(IcButton), findsAtLeastNWidgets(2));
    },
  );

  testWidgets(
    'IcStepFlow + IcMascotStage Step 2 (Orbital) renders 5 capability nodes with zero overflow',
    (tester) async {
      tester.view.physicalSize = const Size(1280, 800);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);

      final node = UiNode.parse({
        'kind': 'stepFlow',
        'key': 'stepflow:onboarding',
        'currentStep': 2,
        'totalSteps': 4,
        'stepLabel': 'Step 2 of 4',
        'backAction': {
          'kind': 'button',
          'key': 'btn:back',
          'label': '← Back',
          'variant': 'Ghost',
        },
        'nextAction': {
          'kind': 'button',
          'key': 'btn:next',
          'label': 'Continue →',
          'variant': 'Primary',
        },
        'content': {
          'kind': 'mascotStage',
          'key': 'mascot:orbital',
          'activeMascotId': 'ino',
          'lottieAsset': 'assets/lottie/mascots/ino/ino.lottie',
          'haloSize': 112,
          'totalItems': 0,
          'orbitalNodes': [
            {
              'key': 'cap:llm',
              'eyebrow': 'PRIMARY LLM · READY',
              'title': 'Qwen 3 14B',
              'highlight': true,
              'checked': false,
            },
            {
              'key': 'cap:talk',
              'eyebrow': 'VOICE-TO-VOICE',
              'title': 'Cascaded Local · Auto',
            },
            {
              'key': 'cap:stt',
              'eyebrow': 'SPEECH-TO-TEXT',
              'title': 'Moonshine · CPU ONNX',
            },
            {
              'key': 'cap:tts',
              'eyebrow': 'TEXT-TO-SPEECH',
              'title': 'Kokoro 82M · CPU ONNX',
            },
            {
              'key': 'cap:embed',
              'eyebrow': 'EMBEDDINGS',
              'title': 'Arctic Embed v2 · 256-D',
            },
          ],
        },
      });

      await tester.pumpWidget(
        IcRootApp(
          themeController: IcThemeController(),
          home: SizedBox.expand(
            child: IcViewHost(node: node, onDispatch: (_) {}),
          ),
        ),
      );
      await tester.pump();

      expect(tester.takeException(), isNull);
      expect(find.text('PRIMARY LLM · READY'), findsOneWidget);
      expect(find.text('VOICE-TO-VOICE'), findsOneWidget);
      expect(find.text('SPEECH-TO-TEXT'), findsOneWidget);
      expect(find.text('TEXT-TO-SPEECH'), findsOneWidget);
      expect(find.text('EMBEDDINGS'), findsOneWidget);
    },
  );

  testWidgets(
    'IcMascotStage Stage 5 DockedExternally renders Portal Ring and reports anchor via CompanionStageBridge',
    (tester) async {
      tester.view.physicalSize = const Size(1280, 820);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      String? syncedMascot;
      bool? syncedDocked;
      Offset? syncedCenter;
      final dockedLocally = ValueNotifier<bool>(false);
      addTearDown(dockedLocally.dispose);

      final node = UiNode.parse({
        'kind': 'mascotStage',
        'key': 'mascot-ready:ino',
        'activeMascotId': 'ino',
        'lottieAsset': 'assets/lottie/mascots/ino/ino.lottie',
        'stateMarker': 'happy',
        'haloSize': 104,
        'totalItems': 0,
        'dockedExternally': true,
        'dockedCaption': 'Ino is floating on your desktop',
      });

      await tester.pumpWidget(
        IcRootApp(
          themeController: IcThemeController(),
          home: CompanionStageBridge(
            onSyncStageAnchor:
                ({
                  required stageKey,
                  required mascotId,
                  required dockedExternally,
                  required haloCenterLogical,
                  required haloSize,
                  required reducedMotion,
                  statusLabel,
                }) {
                  syncedMascot = mascotId;
                  syncedDocked = dockedExternally;
                  syncedCenter = haloCenterLogical;
                },
            onUnregisterStageAnchor: () {},
            orbDockedLocally: dockedLocally,
            child: Center(
              child: IcViewHost(node: node, onDispatch: (_) {}),
            ),
          ),
        ),
      );
      await tester.pump();

      expect(tester.takeException(), isNull);
      expect(find.byKey(const ValueKey('mascot-halo:portal')), findsOneWidget);
      expect(find.text('Ino is floating on your desktop'), findsOneWidget);
      expect(syncedMascot, 'ino');
      expect(syncedDocked, isTrue);
      expect(syncedCenter, isNotNull);
      expect(
        FloatingCompanionScreen.resolveAssetPath('ino'),
        'assets/lottie/mascots/ino/ino.lottie',
      );
      expect(
        FloatingCompanionScreen.resolveAssetPath('sizzy'),
        'assets/lottie/mascots/sizzy/sizzy.lottie',
      );
    },
  );

  testWidgets(
    'FloatingCompanionScreen hides status pill during takeoff/land flight and shows it when idle',
    (tester) async {
      await tester.pumpWidget(
        IcRootApp(
          themeController: IcThemeController(),
          home: const FloatingCompanionScreen(
            initialMascot: 'ino',
            initialMood: 'takeoff',
          ),
        ),
      );
      await tester.pump();
      final takeoffOpacity = tester.widget<AnimatedOpacity>(
        find.byType(AnimatedOpacity),
      );
      expect(takeoffOpacity.opacity, 0.0);

      await tester.pumpWidget(
        IcRootApp(
          themeController: IcThemeController(),
          home: const FloatingCompanionScreen(
            key: ValueKey('floating:idle'),
            initialMascot: 'ino',
            initialMood: 'idle',
          ),
        ),
      );
      await tester.pump();
      final idleOpacity = tester.widget<AnimatedOpacity>(
        find.byType(AnimatedOpacity),
      );
      expect(idleOpacity.opacity, 1.0);
    },
  );
}
