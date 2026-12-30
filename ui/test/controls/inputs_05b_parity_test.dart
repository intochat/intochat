import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/theme.dart';

void main() {
  Widget build05bShowcase(
    IcThemeData theme, {
    ValueChanged<bool>? onCheckChanged,
    ValueChanged<num>? onNumberChanged,
    ValueChanged<String>? onTimeSelected,
    ValueChanged<String>? onChipToggled,
  }) {
    return IcRootApp(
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
              onBrowse: () {},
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
                  onChanged: (_) {},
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
                  onChanged: (_) {},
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
              onSelectModel: () {},
              onSubmit: (_) {},
            ),
            IcChatComposer(
              mode: IcChatComposerMode.focused,
              value: 'Draft Orleans migration...',
              attachments: const ['spec.md'],
              onSubmit: (_) {},
            ),
            IcChatComposer(
              mode: IcChatComposerMode.streaming,
              voiceStatus: 'Listening · 0:14 · Auto-Voice Active',
              onStop: () {},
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

        // Verify IcToggle thumb uses contrastWell (#FFFFFF) in both Light & Dark
        final toggleThumbs = tester
            .widgetList<Container>(
              find.descendant(
                of: find.byType(IcToggle),
                matching: find.byType(Container),
              ),
            )
            .where((c) {
              final d = c.decoration;
              return d is BoxDecoration && d.shape == BoxShape.circle;
            })
            .toList();
        expect(toggleThumbs, isNotEmpty);
        for (final thumb in toggleThumbs) {
          expect(
            (thumb.decoration! as BoxDecoration).color,
            theme.colors.contrastWell,
          );
        }

        // Verify IcCheckBox uses radii.bar (4.0)
        final checkBoxes = tester.widgetList<AnimatedContainer>(
          find.descendant(
            of: find.byType(IcCheckBox),
            matching: find.byType(AnimatedContainer),
          ),
        );
        for (final box in checkBoxes) {
          expect(
            (box.decoration! as BoxDecoration).borderRadius,
            BorderRadius.circular(theme.radii.bar),
          );
        }

        // Verify IcSegmentedControl uses radii.md (8.0), not pill
        final segTrack = tester.widget<Container>(
          find
              .descendant(
                of: find.byType(IcSegmentedControl),
                matching: find.byType(Container),
              )
              .first,
        );
        expect(
          (segTrack.decoration! as BoxDecoration).borderRadius,
          BorderRadius.circular(theme.radii.md),
        );

        // Verify IcFileDropZone renders CustomPaint dashed border
        expect(
          find.descendant(
            of: find.byType(IcFileDropZone),
            matching: find.byType(CustomPaint),
          ),
          findsOneWidget,
        );

        // Verify IcChatComposer state surfaces: idle=recessed, focused=surface, streaming=recessed
        final expectedColors = [
          theme.colors.recessed,
          theme.colors.surface,
          theme.colors.recessed,
        ];
        for (var i = 0; i < 3; i++) {
          final box = tester.widget<AnimatedContainer>(
            find
                .descendant(
                  of: find.byType(IcChatComposer).at(i),
                  matching: find.byType(AnimatedContainer),
                )
                .first,
          );
          expect((box.decoration! as BoxDecoration).color, expectedColors[i]);
        }
      }
    },
  );

  testWidgets(
    '05b · Interactive callbacks fire for CheckBox, NumberBox, TimePicker & FilterChipBar',
    (tester) async {
      bool? checkedVal;
      num? numberVal;
      String? timeVal;
      String? chipId;

      await tester.pumpWidget(
        build05bShowcase(
          IcThemeData.warmPaper(),
          onCheckChanged: (v) => checkedVal = v,
          onNumberChanged: (v) => numberVal = v,
          onTimeSelected: (v) => timeVal = v,
          onChipToggled: (v) => chipId = v,
        ),
      );
      await tester.pumpAndSettle();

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
    },
  );

  testWidgets(
    'IcChatComposer isolates drafts per thread key, prefers server value, and clears on submit',
    (tester) async {
      IcChatComposer.clearDraftCache();
      addTearDown(IcChatComposer.clearDraftCache);

      var activeThread = 'thread-a';
      String? serverValue;
      String? submittedText;
      late StateSetter setHostState;

      await tester.pumpWidget(
        IcRootApp(
          themeOverride: IcThemeData.warmPaper(),
          home: StatefulBuilder(
            builder: (_, setState) {
              setHostState = setState;
              return Center(
                child: IcChatComposer(
                  key: ValueKey('composer:chat:$activeThread'),
                  value: serverValue,
                  onSubmit: (text) => submittedText = text,
                ),
              );
            },
          ),
        ),
      );
      await tester.pumpAndSettle();

      // Type draft in thread-a.
      await tester.enterText(find.byType(EditableText), 'Draft for thread A');
      await tester.pump();
      expect(
        tester.widget<EditableText>(find.byType(EditableText)).controller.text,
        'Draft for thread A',
      );

      // Switch to thread-b: composer starts empty.
      setHostState(() => activeThread = 'thread-b');
      await tester.pumpAndSettle();
      expect(
        tester.widget<EditableText>(find.byType(EditableText)).controller.text,
        isEmpty,
      );

      // Type draft in thread-b.
      await tester.enterText(find.byType(EditableText), 'Draft for thread B');
      await tester.pump();

      // Switch back to thread-a: thread-a draft restores.
      setHostState(() => activeThread = 'thread-a');
      await tester.pumpAndSettle();
      expect(
        tester.widget<EditableText>(find.byType(EditableText)).controller.text,
        'Draft for thread A',
      );

      // Non-null server value takes precedence over cached client draft.
      setHostState(() {
        activeThread = 'thread-b';
        serverValue = 'Server override draft';
      });
      await tester.pumpAndSettle();
      expect(
        tester.widget<EditableText>(find.byType(EditableText)).controller.text,
        'Server override draft',
      );

      // Submit thread-a clears its cached draft.
      setHostState(() {
        activeThread = 'thread-a';
        serverValue = null;
      });
      await tester.pumpAndSettle();
      await tester.tap(find.text('Send'));
      await tester.pump();
      expect(submittedText, 'Draft for thread A');

      setHostState(() => activeThread = 'thread-b');
      await tester.pumpAndSettle();
      setHostState(() => activeThread = 'thread-a');
      await tester.pumpAndSettle();
      expect(
        tester.widget<EditableText>(find.byType(EditableText)).controller.text,
        isEmpty,
      );
    },
  );

  testWidgets(
    'IcChatComposer Escape dismisses popover before stopping streaming reply',
    (tester) async {
      var popoverOpen = true;
      var dismissCount = 0;
      var stopCount = 0;
      late StateSetter setHostState;

      await tester.pumpWidget(
        IcRootApp(
          themeOverride: IcThemeData.warmPaper(),
          home: StatefulBuilder(
            builder: (_, setState) {
              setHostState = setState;
              return Center(
                child: IcChatComposer(
                  key: const ValueKey('composer:chat:stream'),
                  mode: IcChatComposerMode.streaming,
                  popoverOpen: popoverOpen,
                  popoverContent: const Padding(
                    padding: EdgeInsets.all(12),
                    child: Text('Model Picker Popover'),
                  ),
                  onDismissPopover: () {
                    dismissCount++;
                    setHostState(() => popoverOpen = false);
                  },
                  onStop: () => stopCount++,
                ),
              );
            },
          ),
        ),
      );
      await tester.pumpAndSettle();

      // First Escape dismisses the open popover without stopping generation.
      await tester.sendKeyEvent(LogicalKeyboardKey.escape);
      await tester.pumpAndSettle();
      expect(dismissCount, 1);
      expect(stopCount, 0);

      // Focus composer and press Escape again to stop the streaming reply.
      await tester.tap(find.byType(EditableText));
      await tester.pump();
      await tester.sendKeyEvent(LogicalKeyboardKey.escape);
      await tester.pump();
      expect(stopCount, 1);
    },
  );
}
