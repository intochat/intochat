import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/runtime/host/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

void main() {
  testWidgets(
    'Stage 06 AI onboarding, 6-state download row, transfer pill & thinking drawer render with 0 overflow in WarmPaper and WarmInk',
    (tester) async {
      final sduiAiRoot = UiNode.parse({
        'kind': 'column',
        'gap': 12,
        'children': [
          {
            'kind': 'memoryMeter',
            'key': 'meter:vram',
            'label': 'GPU VRAM (Active LLM)',
            'usedGb': 9.0,
            'totalGb': 16.0,
            'accent': 'primary',
            'subtitle': '1.8 GiB desktop reserve',
          },
          {
            'kind': 'memoryMeter',
            'key': 'meter:cpu-perception',
            'label': 'CPU RAM (VAD + STT + TTS + Embed)',
            'usedGb': 0.9,
            'totalGb': 32.0,
            'accent': 'done',
            'subtitle': '0 MB GPU VRAM',
          },
          {
            'kind': 'downloadProgressRow',
            'key': 'row:download:lfm3-1.7b',
            'modelId': 'lfm3-1.7b',
            'displayName': 'LFM3-1.7B (Q4_K_M)',
            'phase': 'Ready',
            'bytesReceived': 1073741824,
            'totalBytes': 1073741824,
            'licenseBadge': 'LFM-1.0',
            'sha256Verified': true,
          },
          {
            'kind': 'downloadProgressRow',
            'key': 'row:download:qwen3-8b',
            'modelId': 'qwen3-8b',
            'displayName': 'Qwen3-8B (Q4_K_M)',
            'phase': 'Downloading',
            'bytesReceived': 2576980377,
            'totalBytes': 5153960755,
            'speedBytesPerSec': 41800000,
            'etaSeconds': 28,
            'licenseBadge': 'Apache-2.0',
            'onPause': {'target': '.', 'signal': 'settings.ai.pause-model'},
            'onCancel': {
              'target': '.',
              'signal': 'settings.ai.uninstall-model',
            },
          },
        ],
      });

      for (final mode in const [IcThemeMode.light, IcThemeMode.dark]) {
        for (final size in const [Size(1280, 800), Size(720, 520)]) {
          tester.view.physicalSize = size;
          tester.view.devicePixelRatio = 1.0;
          addTearDown(tester.view.reset);

          final themeController = IcThemeController(initialMode: mode);
          addTearDown(themeController.dispose);

          await tester.pumpWidget(
            IcRootApp(
              themeController: themeController,
              home: SingleChildScrollView(
                padding: const EdgeInsets.all(16),
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  spacing: 12,
                  children: [
                    IcTransferActivityPill(
                      transfers: const [
                        TransferActivityItem(
                          modelId: 'lfm3-1.7b',
                          displayName: 'LFM3-1.7B',
                          phase: 'Downloading',
                          bytesReceived: 450000000,
                          totalBytes: 1073741824,
                          speedBytesPerSec: 34200000,
                          etaSeconds: 18,
                        ),
                      ],
                      onTap: () {},
                    ),
                    IcHydrationBanner(
                      modelName: 'LFM3-1.7B',
                      progress: 0.42,
                      speedLabel: '34.2 MB/s',
                      etaLabel: '18s',
                      onInstantBridge: () {},
                      onImportOfflinePack: () {},
                    ),
                    const IcThinkingDrawer(
                      text: '<think>Internal reasoning step</think>',
                      durationLabel: '1.4s',
                    ),
                    IcViewHost(node: sduiAiRoot, onDispatch: (_) {}),
                  ],
                ),
              ),
            ),
          );
          await tester.pump();

          expect(find.text('GPU VRAM (Active LLM)'), findsOneWidget);
          expect(find.text('0 MB GPU VRAM'), findsOneWidget);
          expect(find.text('Ready · SHA-256 Verified'), findsOneWidget);
          expect(
            find.text('Thought for 1.4s · Show reasoning'),
            findsOneWidget,
          );
          expect(find.textContaining('<think>'), findsNothing);
          expect(tester.takeException(), isNull);
        }
      }
    },
  );
}
