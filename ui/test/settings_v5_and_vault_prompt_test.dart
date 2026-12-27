import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/core/design/ic_theme.dart';
import 'package:intochat_os_flutter_shell/core/neuron_ui/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/core/neuron_ui/ui_node.dart';

void main() {
  testWidgets(
    'Settings 14-section NavigationView and SecureWindow ModalOverlay render with zero overflow',
    (tester) async {
      final settingsRoot = UiNode.parse({
        'kind': 'navigationView',
        'key': 'nav:settings',
        'sidebarWidth': 248,
        'searchKey': 'textbox:settings-search',
        'searchValue': '',
        'searchPlaceholder': 'Search settings',
        'onSearch': {'target': '.', 'signal': 'settings.search'},
        'items': [
          {
            'id': 'general',
            'label': 'General',
            'icon': 'settings',
            'selected': false,
          },
          {
            'id': 'vault',
            'label': 'API Keys & Vault',
            'icon': 'key-round',
            'selected': true,
          },
          {
            'id': 'danger',
            'label': 'Danger Zone',
            'icon': 'triangle-alert',
            'danger': true,
            'dividerBefore': true,
          },
        ],
        'content': {
          'kind': 'column',
          'gap': 12,
          'children': [
            {
              'kind': 'heading',
              'value': 'API Keys & Vault',
              'level': 2,
              'subtitle': 'Encrypted PIN-Vault secrets',
            },
            {
              'kind': 'settingRow',
              'key': 'row:secret:OPENROUTER_API_KEY',
              'title': 'OpenRouter API Key (••••9c4e)',
              'description': 'Encrypted in PIN-Vault',
              'control': {
                'kind': 'button',
                'key': 'btn:add-secret',
                'label': '+ Add Secret',
                'icon': 'plus',
                'intent': {'kind': 'openWindow', 'arg': 'vault-prompt'},
              },
            },
          ],
        },
      });

      final vaultPromptRoot = UiNode.parse({
        'kind': 'modalOverlay',
        'key': 'modal:vault-prompt',
        'title': 'Add Secret to PIN-Vault',
        'width': 520,
        'secureCaptureGuard': true,
        'content': {
          'kind': 'column',
          'gap': 10,
          'children': [
            {
              'kind': 'banner',
              'key': 'banner:capture-guard',
              'title': 'Isolated PIN-Vault Window',
              'message': 'Only you see this window. Assistant never sees what you type.',
              'tone': 'success',
            },
            {
              'kind': 'textBox',
              'key': 'textbox:secret-name',
              'label': 'Secret Name',
              'value': 'OPENROUTER_API_KEY',
            },
            {
              'kind': 'textBox',
              'key': 'textbox:secret-value',
              'label': 'Secret Value',
              'kindName': 'secret',
              'value': '',
            },
          ],
        },
      });

      for (final size in const [Size(1280, 820), Size(720, 520)]) {
        tester.view.physicalSize = size;
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.resetPhysicalSize);

        await tester.pumpWidget(
          IcRootApp(
            home: SizedBox.expand(
              child: IcViewHost(node: settingsRoot, onDispatch: (_) {}),
            ),
          ),
        );
        await tester.pump();
        expect(find.text('API Keys & Vault'), findsWidgets);
        expect(find.text('Danger Zone'), findsOneWidget);
        expect(tester.takeException(), isNull);

        await tester.pumpWidget(
          IcRootApp(
            home: SizedBox.expand(
              child: IcViewHost(node: vaultPromptRoot, onDispatch: (_) {}),
            ),
          ),
        );
        await tester.pump();
        expect(find.text('Capture Guard'), findsOneWidget);
        expect(
          find.text(
            'Only you see this window. Assistant never sees what you type.',
          ),
          findsOneWidget,
        );
        expect(tester.takeException(), isNull);
      }
    },
  );
}
