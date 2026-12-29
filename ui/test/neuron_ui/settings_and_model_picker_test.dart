import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_segmented_control.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_select.dart';
import 'package:intochat_os_flutter_shell/controls/layout/ic_setting_row.dart';
import 'package:intochat_os_flutter_shell/controls/overlays/ic_provider_model_picker.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

void main() {
  testWidgets(
    'IcSettingRow with 4-option IcSegmentedControl has zero overflow at 720px, 940px, and 1280px',
    (tester) async {
      const options = [
        IcSelectOption(id: 'local-only', label: 'Local Only'),
        IcSelectOption(id: 'local-first', label: 'Local First'),
        IcSelectOption(id: 'balanced', label: 'Balanced'),
        IcSelectOption(id: 'frontier', label: 'Cloud Frontier'),
      ];

      for (final width in [720.0, 940.0, 1280.0]) {
        await tester.binding.setSurfaceSize(Size(width, 600));
        await tester.pumpWidget(
          Directionality(
            textDirection: TextDirection.ltr,
            child: IcTheme(
              data: IcThemeData.warmPaper(),
              child: Align(
                alignment: Alignment.topLeft,
                child: SizedBox(
                  width: width - 260,
                  child: IcSettingSection(
                    eyebrow: 'IntoChat Inference',
                    children: [
                      IcSettingRow(
                        title: 'Intelligence Mode',
                        description:
                            'Local First keeps everything on-device; Balanced uses OpenAI for Deep Reasoning.',
                        control: IcSegmentedControl(
                          selectedId: 'local-first',
                          options: options,
                          onChanged: (_) {},
                        ),
                      ),
                    ],
                  ),
                ),
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();
        expect(tester.takeException(), isNull);
        expect(find.text('Local First'), findsOneWidget);
        expect(find.text('Cloud Frontier'), findsOneWidget);
      }

      await tester.binding.setSurfaceSize(null);
    },
  );

  testWidgets(
    'IcProviderModelPicker selects configured local models and gates unconfigured OpenAI',
    (tester) async {
      String? selectedModel;
      var managedPressed = false;

      await tester.pumpWidget(
        Directionality(
          textDirection: TextDirection.ltr,
          child: IcTheme(
            data: IcThemeData.warmPaper(),
            child: Center(
              child: IcProviderModelPicker(
                selectedModelId: 'intochat/auto',
                onSelectModel: (id) => selectedModel = id,
                onManageProviders: () => managedPressed = true,
                providers: const [
                  IcProviderPickerGroup(
                    providerId: 'intochat',
                    displayName: 'IntoChat',
                    brandAsset: 'assets/icons/svg/intochat.svg',
                    isConfigured: true,
                    statusDetail: 'Local AI',
                    models: [
                      IcProviderModelItem(
                        modelId: 'intochat/auto',
                        displayName: 'IntoChat Auto',
                        subtitle: 'Auto · Ollama qwen3:14b',
                        isLocal: true,
                        tags: ['Auto'],
                      ),
                    ],
                  ),
                  IcProviderPickerGroup(
                    providerId: 'openai',
                    displayName: 'OpenAI',
                    brandAsset: 'assets/icons/svg/openai.svg',
                    isConfigured: false,
                    statusDetail: 'Connect API key',
                    models: [
                      IcProviderModelItem(
                        modelId: 'gpt-5',
                        displayName: 'GPT-5',
                        subtitle: 'Flagship reasoning',
                        tags: ['OpenAI'],
                      ),
                    ],
                  ),
                ],
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();
      expect(tester.takeException(), isNull);

      await tester.tap(find.text('IntoChat Auto'));
      await tester.pump();
      expect(selectedModel, 'intochat/auto');

      await tester.tap(find.text('OpenAI'));
      await tester.pumpAndSettle();
      expect(find.text('Connect OpenAI'), findsOneWidget);
      expect(find.text('Connect in Settings'), findsOneWidget);

      await tester.tap(find.text('Connect in Settings'));
      await tester.pump();
      expect(managedPressed, isTrue);
    },
  );
}
