import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

// Reads the PNG IHDR: bytes 16-19 hold the width, 20-23 the height, both
// big-endian. This runs on every platform, so a deleted or resized golden
// fails even where the Windows-only pixel net is skipped.
void _expectGoldenSize(String path, int width, int height) {
  final file = File(path);
  expect(file.existsSync(), isTrue, reason: 'missing golden $path');
  final bytes = file.readAsBytesSync();
  expect(bytes.length, greaterThanOrEqualTo(24), reason: '$path is not a PNG');
  expect(_bigEndian(bytes, 16), width, reason: '$path width');
  expect(_bigEndian(bytes, 20), height, reason: '$path height');
}

int _bigEndian(List<int> bytes, int offset) =>
    (bytes[offset] << 24) |
    (bytes[offset + 1] << 16) |
    (bytes[offset + 2] << 8) |
    bytes[offset + 3];

// The captured RepaintBoundary is 712 px wide (the SizedBox below); its height
// follows the pattern's content, so each golden has its own committed height.
const _goldenSizes = <String, (int, int)>{
  'settings_page': (712, 372),
  'session_rows': (712, 372),
  'conversation': (712, 372),
  'status_and_tags': (712, 22),
  'composer': (712, 46),
};

/// Design-parity goldens: each ported pattern drawn the way the prototype
/// draws it (E:\intochat\design), on the warm Ink & Paper theme, light and
/// dark. A pattern that drifts from the design shows here first.
Future<void> _loadInter() async {
  for (final (family, file) in [
    ('Inter', 'Inter-Regular'),
    ('Inter', 'Inter-Medium'),
    ('Inter', 'Inter-SemiBold'),
    ('Inter', 'Inter-Bold'),
    ('InterDisplay', 'InterDisplay-Bold'),
    ('InterDisplay', 'InterDisplay-ExtraBold'),
  ]) {
    final loader = FontLoader(family)
      ..addFont(
        File('assets/fonts/$file.ttf').readAsBytes().then(ByteData.sublistView),
      );
    await loader.load();
  }
}

final _patterns = <String, Widget Function()>{
  'settings_page': () => Builder(
    builder: (context) => Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        UiSectionHeader(
          title: 'Muncly CRM',
          line: 'Contacts, deals and tasks. Ino can read and change them for you.',
          backLabel: 'Apps',
          onBack: () {},
          meta: const UiStatusWord(
            tone: UiNodeTone.done,
            label: 'Connected · 6 tools',
          ),
        ),
        const UiGroupLabel('Ino access', first: true),
        const UiSettingRow(
          first: true,
          label: 'Ino can use this app',
          help: 'Ino reads records when you ask about them.',
        ),
        const UiSettingRow(
          label: 'Ask before changes',
          help: 'Creating, updating or deleting waits for your OK.',
          control: UiTag('Changes'),
        ),
      ],
    ),
  ),
  'session_rows': () => const Column(
    crossAxisAlignment: CrossAxisAlignment.stretch,
    children: [
      UiSidebarHeading('Friends & rooms'),
      UiSessionRow(
        title: 'Ino',
        icon: LucideIcons.messagesSquare,
        preview: 'Here are your 4 open leads.',
        active: true,
      ),
      UiSessionRow(
        title: 'Marcus Reid',
        icon: LucideIcons.user,
        preview: 'sounds good, send the deck',
        unread: 2,
      ),
      UiSessionRow(
        title: 'Weekly review',
        icon: LucideIcons.messageSquare,
        working: true,
      ),
    ],
  ),
  'conversation': () => Column(
    children: [
      UiThreadHeader(
        title: 'Ino',
        leading: const UiInoTile(size: 28),
        status: 'online',
        statusIcon: LucideIcons.circleCheck,
        actions: [
          UiIconBtn(icon: LucideIcons.phone, hint: 'Call Ino', onTap: () {}),
        ],
      ),
      const UiMessageFrame(
        isMine: true,
        child: UiUserBubble(
          child: Text('Which leads are still open in Muncly?'),
        ),
      ),
      UiMessageFrame(
        isMine: false,
        child: UiAssistantMessage(
          body: const Text(
            'Four leads are open. Aiko Tanaka at Kitefield is the oldest, untouched for 7 days.',
          ),
          model: 'Claude Sonnet 5.5',
          keepActionsVisible: true,
          actions: [
            UiMessageAction(icon: LucideIcons.copy, hint: 'Copy', onTap: () {}),
            UiMessageAction(
              icon: LucideIcons.rotateCcw,
              hint: 'Retry',
              onTap: () {},
            ),
          ],
        ),
      ),
    ],
  ),
  'status_and_tags': () => const Wrap(
    spacing: 16,
    runSpacing: 12,
    children: [
      UiStatusWord(tone: UiNodeTone.done, label: 'Connected'),
      UiStatusWord(tone: UiNodeTone.error, label: 'Unreachable'),
      UiStatusWord(tone: UiNodeTone.neutral, label: 'Not connected'),
      UiTag('Reads'),
      UiTag('Changes', tone: UiNodeTone.accent),
    ],
  ),
  'composer': () => UiComposerFrame(
    focused: false,
    padding: const EdgeInsets.fromLTRB(14, 8, 8, 8),
    child: Builder(
      builder: (context) => Row(
        children: [
          Expanded(
            child: Text(
              'Message Ino…',
              style: UiType.textStyle(
                14,
                color: UiColors.of(context).textSubtle,
              ),
            ),
          ),
          UiIconBtn(
            icon: LucideIcons.mic,
            hint: 'Hold to record',
            onTap: () {},
          ),
        ],
      ),
    ),
  ),
};

void main() {
  for (final theme in ['light', 'dark']) {
    for (final entry in _patterns.entries) {
      final (width, height) = _goldenSizes[entry.key]!;
      test(
        'pattern ${entry.key} $theme golden is ${width}x$height',
        () => _expectGoldenSize(
          'test/goldens/pattern_${entry.key}_$theme.png',
          width,
          height,
        ),
      );
    }
  }
  if (!Platform.isWindows) {
    return;
  }
  setUpAll(_loadInter);
  for (final theme in ['light', 'dark']) {
    for (final entry in _patterns.entries) {
      testWidgets('pattern ${entry.key} $theme', (tester) async {
        tester.view.physicalSize = const Size(760, 420);
        tester.view.devicePixelRatio = 1;
        addTearDown(tester.view.reset);
        debugDisableShadows = false;
        try {
          await tester.pumpWidget(
            MaterialApp(
              debugShowCheckedModeBanner: false,
              theme: UiTheme.intochat(
                theme == 'light' ? Brightness.light : Brightness.dark,
              ),
              home: Builder(
                builder: (context) => Material(
                  type: MaterialType.canvas,
                  color: UiColors.of(context).surfacePage,
                  child: Padding(
                    padding: const EdgeInsets.all(24),
                    child: Align(
                      alignment: Alignment.topLeft,
                      child: SizedBox(
                        width: 712,
                        child: RepaintBoundary(
                          key: const ValueKey('pattern'),
                          child: ColoredBox(
                            color: UiColors.of(context).surfacePage,
                            child: entry.value(),
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
              ),
            ),
          );
          await tester.pump(const Duration(milliseconds: 300));
          await expectLater(
            find.byKey(const ValueKey('pattern')),
            matchesGoldenFile('pattern_${entry.key}_$theme.png'),
          );
        } finally {
          debugDisableShadows = true;
        }
      }, tags: ['golden']);
    }
  }
}
