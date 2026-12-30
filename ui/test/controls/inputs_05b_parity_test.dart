import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/theme.dart';

void main() {
  Widget build05bShowcase(
    IcThemeData theme, {
    ValueChanged<bool>? onToggleChanged,
    ValueChanged<String>? onSegmentChanged,
    VoidCallback? onBrowse,
    VoidCallback? onComposerSelectModel,
    ValueChanged<String>? onComposerSubmit,
    VoidCallback? onComposerStop,
    ValueChanged<bool>? onCheckChanged,
    ValueChanged<num>? onNumberChanged,
    ValueChanged<String>? onTimeSelected,
    ValueChanged<String>? onChipToggled,
  }) {
    return IcRootApp(
      key: ValueKey(theme.brightness),
      themeOverride: theme,
      home: SingleChildScrollView(
        padding: const EdgeInsets.all(16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          spacing: 12,
          children: [
            const Row(
              spacing: 10,
              children: [
                Expanded(child: IcTextBox(placeholder: 'Default input...')),
                Expanded(
                  child: IcTextBox(value: 'Invalid key', error: 'Key rejected'),
                ),
              ],
            ),
            const IcTextBox(
              kind: IcTextBoxKind.search,
              placeholder: 'Search settings, apps & commands...',
              shortcutHint: 'Ctrl + /',
            ),
            const IcTextBox(
              kind: IcTextBoxKind.secret,
              value: 'sk-proj-9c4e',
              sealed: true,
            ),
            const IcPinInput(value: '482', helper: '6-digit PIN-Vault OTP'),
            const IcTextBox(
              kind: IcTextBoxKind.multiline,
              value: 'Multi-line TextArea for Notes, Tasks & System Prompts...',
              maxLength: 500,
            ),
            IcInlineSave(
              label: '',
              value: 'Project Roadmap Q3',
              onSave: (_) {},
            ),
            Row(
              spacing: 12,
              children: [
                IcNumberBox(
                  value: 4096,
                  step: 256,
                  unit: 'tokens',
                  onChanged: onNumberChanged ?? (_) {},
                ),
                Expanded(
                  child: IcSelect(
                    label: '',
                    showLabel: false,
                    searchable: true,
                    selectedId: 'sonnet',
                    options: const [
                      IcSelectOption(
                        id: 'sonnet',
                        label: 'Combobox: Claude Sonnet 4.6',
                      ),
                      IcSelectOption(id: 'gemini', label: 'Gemini 2.5 Pro'),
                    ],
                    onChanged: (_) {},
                  ),
                ),
              ],
            ),
            IcTagInput(
              tags: const ['orleans', 'net11', 'aot'],
              onChanged: (_) {},
            ),
            IcFileDropZone(
              prompt: 'Drop PDF, PNG, or .figcraft here',
              acceptHint: 'Max 50 MB',
              onBrowse: onBrowse ?? () {},
            ),
            Wrap(
              spacing: 12,
              runSpacing: 8,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                IcToggle(
                  label: '',
                  showLabel: false,
                  value: false,
                  onChanged: onToggleChanged ?? (_) {},
                ),
                IcToggle(
                  label: '',
                  showLabel: false,
                  value: true,
                  onChanged: (_) {},
                ),
                IcCheckBox(
                  label: 'Unchecked',
                  value: false,
                  onChanged: onCheckChanged ?? (_) {},
                ),
                IcCheckBox(label: 'Checked', value: true, onChanged: (_) {}),
                IcRadioGroup(
                  horizontal: true,
                  selectedId: 'b',
                  options: const [
                    IcSelectOption(id: 'a', label: 'Off'),
                    IcSelectOption(id: 'b', label: 'On'),
                  ],
                  onChanged: (_) {},
                ),
                IcSegmentedControl(
                  selectedId: 'auto',
                  options: const [
                    IcSelectOption(id: 'auto', label: 'Auto'),
                    IcSelectOption(id: 'fast', label: 'Fast'),
                    IcSelectOption(id: 'deep', label: 'Deep'),
                  ],
                  onChanged: onSegmentChanged ?? (_) {},
                ),
              ],
            ),
            IcSlider(
              label: 'Temperature',
              value: 0.7,
              min: 0,
              max: 1,
              step: 0.1,
              onChanged: (_) {},
            ),
            IcRangeSlider(
              label: 'RangeSlider',
              start: 20,
              end: 80,
              min: 0,
              max: 100,
              prefix: r'$',
              onChanged: (_) {},
            ),
            IcFilterChipBar(
              chips: const [
                FilterChipItemUiModel(
                  id: 'all',
                  label: 'All',
                  count: 42,
                  selected: true,
                ),
                FilterChipItemUiModel(
                  id: 'open',
                  label: 'Open',
                  count: 14,
                  selected: true,
                ),
                FilterChipItemUiModel(
                  id: 'working',
                  label: 'Working',
                  count: 9,
                ),
              ],
              onToggle: onChipToggled ?? (_) {},
              onClearAll: () {},
            ),
            Wrap(
              spacing: 12,
              runSpacing: 12,
              children: [
                IcDatePicker(
                  valueIso: '2026-12-27',
                  now: DateTime(2026, 12, 27),
                  onSelected: (_) {},
                ),
                IcTimePicker(
                  value: '09:30 AM',
                  presets: const ['09:00', '14:00', '18:00'],
                  onSelected: onTimeSelected ?? (_) {},
                ),
                IcColorPicker(valueHex: '#1F5EFF', onSelected: (_) {}),
              ],
            ),
            IcChatComposer(
              mode: IcChatComposerMode.idle,
              placeholder: 'Ask anything... (Idle · Borderless)',
              modelLabel: 'IC|',
              onSelectModel: onComposerSelectModel ?? () {},
              onSubmit: (_) {},
            ),
            IcChatComposer(
              mode: IcChatComposerMode.focused,
              value: 'Draft Orleans migration...',
              attachments: const ['spec.md'],
              onSubmit: onComposerSubmit ?? (_) {},
            ),
            IcChatComposer(
              mode: IcChatComposerMode.streaming,
              voiceStatus: 'Listening · 0:14 · Auto-Voice Active',
              onStop: onComposerStop ?? () {},
            ),
          ],
        ),
      ),
    );
  }

  testWidgets(
    '05b · All 21 input, picker & composer controls render cleanly in WarmPaper & WarmInk',
    (tester) async {
      for (final theme in [
        IcThemeData.warmPaper(),
        IcThemeData.obsidianInk(),
      ]) {
        await tester.pumpWidget(build05bShowcase(theme));
        await tester.pumpAndSettle();

        expect(find.text('Ctrl + /'), findsOneWidget);
        expect(find.text('SEALED'), findsOneWidget);
        expect(find.text('6-digit PIN-Vault OTP'), findsOneWidget);
        expect(find.text('4096 tokens'), findsOneWidget);
        expect(find.text('Browse files'), findsOneWidget);
        expect(find.text('December 2026'), findsOneWidget);
        expect(find.text('09:30 AM'), findsOneWidget);
        expect(find.text('#1F5EFF · 100%'), findsOneWidget);
        expect(find.text('Stop'), findsOneWidget);
        expect(tester.takeException(), isNull);
      }
    },
  );

  testWidgets(
    '05b · Interactive callbacks fire for Toggle, SegmentedControl, FileDropZone, ChatComposer, CheckBox, NumberBox, TimePicker & FilterChipBar in both themes',
    (tester) async {
      for (final theme in [
        IcThemeData.warmPaper(),
        IcThemeData.obsidianInk(),
      ]) {
        bool? toggleVal;
        String? segmentVal;
        var browsed = false;
        var modelSelected = false;
        String? submittedText;
        var stopped = false;
        bool? checkedVal;
        num? numberVal;
        String? timeVal;
        String? chipId;

        await tester.pumpWidget(
          build05bShowcase(
            theme,
            onToggleChanged: (v) => toggleVal = v,
            onSegmentChanged: (v) => segmentVal = v,
            onBrowse: () => browsed = true,
            onComposerSelectModel: () => modelSelected = true,
            onComposerSubmit: (v) => submittedText = v,
            onComposerStop: () => stopped = true,
            onCheckChanged: (v) => checkedVal = v,
            onNumberChanged: (v) => numberVal = v,
            onTimeSelected: (v) => timeVal = v,
            onChipToggled: (v) => chipId = v,
          ),
        );
        await tester.pumpAndSettle();

        final firstToggle = find.byType(IcToggle).first;
        await tester.ensureVisible(firstToggle);
        await tester.tap(firstToggle);
        expect(toggleVal, isTrue);

        await tester.ensureVisible(find.text('Deep'));
        await tester.tap(find.text('Deep'));
        expect(segmentVal, 'deep');

        await tester.ensureVisible(find.text('Browse files'));
        await tester.tap(find.text('Browse files'));
        expect(browsed, isTrue);

        await tester.ensureVisible(find.text('IC|'));
        await tester.tap(find.text('IC|'));
        expect(modelSelected, isTrue);

        final focusedSend = find.descendant(
          of: find.byType(IcChatComposer).at(1),
          matching: find.text('Send'),
        );
        await tester.ensureVisible(focusedSend);
        await tester.tap(focusedSend);
        expect(submittedText, 'Draft Orleans migration...');

        await tester.ensureVisible(find.text('Stop'));
        await tester.tap(find.text('Stop'));
        expect(stopped, isTrue);

        await tester.ensureVisible(find.text('Unchecked'));
        await tester.tap(find.text('Unchecked'));
        expect(checkedVal, isTrue);

        await tester.ensureVisible(find.text('14:00'));
        await tester.tap(find.text('14:00'));
        expect(timeVal, '14:00');

        await tester.ensureVisible(find.text('Working (9)'));
        await tester.tap(find.text('Working (9)'));
        expect(chipId, 'working');

        final plusFinder = find.descendant(
          of: find.byType(IcNumberBox),
          matching: find.byType(IcIcon),
        );
        await tester.ensureVisible(plusFinder.last);
        await tester.tap(plusFinder.last);
        expect(numberVal, 4352);
      }
    },
  );
}
