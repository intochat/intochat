@Tags(['golden'])
library;

import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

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
            kind: UiStatusKind.ok,
            label: 'Connected · 6 tools',
          ),
        ),
        const UiGroupLabel('Ino access', first: true),
        const UiPanel(
          child: Column(
            children: [
              UiSettingRow(
                first: true,
                label: 'Ino can use this app',
                help: 'Ino reads records when you ask about them.',
              ),
              UiSettingRow(
                label: 'Ask before changes',
                help: 'Creating, updating or deleting waits for your OK.',
                control: UiTag('Changes'),
              ),
            ],
          ),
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
      UiStatusWord(kind: UiStatusKind.ok, label: 'Connected'),
      UiStatusWord(kind: UiStatusKind.error, label: 'Unreachable'),
      UiStatusWord(kind: UiStatusKind.idle, label: 'Not connected'),
      UiTag('Reads'),
      UiTag('Changes', tone: UiTagTone.accent),
      UiKeyCap('Esc'),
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
  if (!Platform.isWindows) {
    test(
      'pattern goldens',
      () {},
      skip: 'Goldens are Windows-rendered; Windows-local regression net only.',
    );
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
      });
    }
  }
}
