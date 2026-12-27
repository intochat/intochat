import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/theme.dart';

void main() {
  Widget build07bShowcase(
    IcThemeData theme, {
    ValueChanged<String>? onSelectProvider,
    ValueChanged<String>? onLaunchTray,
    ValueChanged<String>? onUnlock,
    ValueChanged<String>? onSelectAction,
  }) {
    return IcRootApp(
      themeOverride: theme,
      home: SingleChildScrollView(
        padding: const EdgeInsets.all(16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: 14,
          children: [
            IcProviderTilePopover(
              providers: const [
                IcProviderTileItem(
                  id: 'intochat',
                  name: 'IntoChat',
                  subtitle: 'Auto · Active',
                  isIntoChat: true,
                  selected: true,
                ),
                IcProviderTileItem(
                  id: 'claude',
                  name: 'Claude',
                  subtitle: 'Sonnet 4.6',
                  icon: 'sparkles',
                ),
                IcProviderTileItem(
                  id: 'openai',
                  name: 'OpenAI',
                  subtitle: 'GPT-5',
                  icon: 'cpu',
                ),
                IcProviderTileItem(
                  id: 'gemini',
                  name: 'Gemini',
                  subtitle: '2.5 Pro',
                  icon: 'sparkles',
                ),
                IcProviderTileItem(
                  id: 'qwen',
                  name: 'Qwen',
                  subtitle: 'Max 2.5',
                  icon: 'cpu',
                ),
                IcProviderTileItem(
                  id: 'ollama',
                  name: 'Ollama',
                  subtitle: 'Local GPU',
                  icon: 'terminal',
                ),
              ],
              onSelect: onSelectProvider ?? (_) {},
            ),
            Wrap(
              spacing: 12,
              runSpacing: 12,
              children: [
                IcSystemTrayFlyout(
                  tiles: const [
                    IcQuickLaunchTile(
                      id: 'chat',
                      label: 'Chat',
                      isIntoChat: true,
                    ),
                    IcQuickLaunchTile(
                      id: 'cmd',
                      label: 'Command',
                      icon: 'terminal',
                    ),
                    IcQuickLaunchTile(
                      id: 'tasks',
                      label: 'Tasks',
                      icon: 'check',
                    ),
                    IcQuickLaunchTile(
                      id: 'notes',
                      label: 'Notes',
                      icon: 'file-text',
                    ),
                  ],
                  onLaunch: onLaunchTray ?? (_) {},
                  onOpenSettings: () {},
                  onQuit: () {},
                ),
                IcSecureWindow(
                  pinValue: '48',
                  onUnlock: onUnlock ?? (_) {},
                ),
              ],
            ),
            IcCommandCenter(
              apps: const [
                IcQuickLaunchTile(id: 'chat', label: 'Chat', isIntoChat: true),
                IcQuickLaunchTile(id: 'tasks', label: 'Tasks', icon: 'check'),
                IcQuickLaunchTile(
                  id: 'notes',
                  label: 'Notes',
                  icon: 'file-text',
                ),
                IcQuickLaunchTile(id: 'files', label: 'Files', icon: 'folder'),
                IcQuickLaunchTile(
                  id: 'gallery',
                  label: 'Gallery',
                  icon: 'image',
                ),
                IcQuickLaunchTile(
                  id: 'settings',
                  label: 'Settings',
                  icon: 'sliders',
                ),
              ],
              actions: const [
                IcCommandAction(
                  id: 'new-chat',
                  label: 'New Chat with IntoChat Auto',
                  shortcut: 'Enter',
                  selected: true,
                ),
                IcCommandAction(
                  id: 'ai-settings',
                  label: 'Open AI & Providers Settings',
                  shortcut: 'Ctrl + ,',
                ),
              ],
              onLaunchApp: (_) {},
              onSelectAction: onSelectAction ?? (_) {},
            ),
          ],
        ),
      ),
    );
  }

  testWidgets(
    '07b · All 4 flagship OS overlays render cleanly in WarmPaper & WarmInk',
    (tester) async {
      for (final theme in [IcThemeData.warmPaper(), IcThemeData.obsidianInk()]) {
        await tester.pumpWidget(build07bShowcase(theme));
        await tester.pumpAndSettle();

        expect(find.text('IntoChat'), findsOneWidget);
        expect(find.text('Auto · Active'), findsOneWidget);
        expect(find.text('IntoChat OS · Quick Launch'), findsOneWidget);
        expect(find.text('Unlock IntoChat PIN-Vault'), findsOneWidget);
        expect(find.text('Unlock Vault'), findsOneWidget);
        expect(find.text('New Chat with IntoChat Auto'), findsOneWidget);
        expect(find.text('Ctrl + ,'), findsOneWidget);
      }
    },
  );

  testWidgets('07b · Flagship overlay interactive callbacks fire cleanly', (
    tester,
  ) async {
    String? provider;
    String? trayApp;
    String? unlockedPin;
    String? action;

    await tester.pumpWidget(
      build07bShowcase(
        IcThemeData.warmPaper(),
        onSelectProvider: (id) => provider = id,
        onLaunchTray: (id) => trayApp = id,
        onUnlock: (pin) => unlockedPin = pin,
        onSelectAction: (id) => action = id,
      ),
    );
    await tester.pumpAndSettle();

    await tester.tap(find.text('Claude'));
    expect(provider, 'claude');

    await tester.ensureVisible(find.text('Command'));
    await tester.tap(find.text('Command'));
    expect(trayApp, 'cmd');

    await tester.ensureVisible(find.text('Unlock Vault'));
    await tester.tap(find.text('Unlock Vault'));
    expect(unlockedPin, '48');

    await tester.ensureVisible(find.text('Open AI & Providers Settings'));
    await tester.tap(find.text('Open AI & Providers Settings'));
    expect(action, 'ai-settings');
  });
}
