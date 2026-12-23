import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  NodeContext ctx() => NodeContext(
    view: 'local/app.muncly/default',
    generation: 1,
    send: (_) async => null,
  );

  testWidgets(
    'an app shell tells its window the status dot and the address to open',
    (tester) async {
      final reported = <WindowAppStatus>[];
      const shell = AppShellNode(
        key: 'muncly-shell',
        sidebar: null,
        toolbar: null,
        inspector: null,
        transition: '',
        edgeToEdge: true,
        windowStatus: 'ok',
        windowStatusLabel: 'Connected · 14 MCP tool(s)',
        sidebarResizable: true,
        paneToggles: true,
        externalUrl: 'https://mcpdemo-crm.munc.ly',
        body: TextNode(
          value: 'crm',
          tone: 'neutral',
          tabular: false,
          mono: false,
          size: 14,
        ),
        automationName: 'Muncly CRM',
      );

      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.light(null),
          home: Scaffold(
            body: WindowStatusScope(
              onStatus: reported.add,
              child: NodeRenderer.render(shell, ctx()),
            ),
          ),
        ),
      );
      await tester.pump();

      expect(
        reported.last,
        const WindowAppStatus(
          status: 'ok',
          label: 'Connected · 14 MCP tool(s)',
          externalUrl: 'https://mcpdemo-crm.munc.ly',
        ),
      );

      await tester.pumpWidget(const MaterialApp(home: SizedBox()));
      await tester.pump();
      expect(reported.last, WindowAppStatus.none);
    },
  );

  testWidgets('a sidebar row shows its thread'
      's latest line under the name', (t) async {
    await t.pumpWidget(
      MaterialApp(
        theme: UiTheme.light(null),
        home: Scaffold(
          body: NodeRenderer.render(
            const NavItemNode(
              key: 'session-room-dm-1',
              label: 'Marcus Reid',
              icon: 'user',
              action: 'switch-conversation',
              selected: false,
              badge: '2',
              command: null,
              automationName: 'Marcus Reid',
              subtitle: 'sounds good, send the deck',
            ),
            ctx(),
          ),
        ),
      ),
    );
    expect(find.text('Marcus Reid'), findsOneWidget);
    expect(find.text('sounds good, send the deck'), findsOneWidget);
  });
}
