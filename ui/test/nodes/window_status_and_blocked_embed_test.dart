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

      // A view that leaves its window clears what it asked for.
      await tester.pumpWidget(const MaterialApp(home: SizedBox()));
      await tester.pump();
      expect(reported.last, WindowAppStatus.none);
    },
  );

  testWidgets('a site that refuses framing is one card with Open in browser', (
    tester,
  ) async {
    await tester.pumpWidget(
      MaterialApp(
        theme: UiTheme.light(null),
        home: const Scaffold(
          body: BlockedEmbedCard(
            title: 'Muncly CRM',
            url: 'https://mcpdemo-crm.munc.ly',
            height: 400,
          ),
        ),
      ),
    );

    expect(find.text("Muncly CRM can't open inside IntoChat"), findsOneWidget);
    expect(
      find.text('The site blocks embedding. It opens in your browser instead.'),
      findsOneWidget,
    );
    expect(
      find.byKey(const ValueKey('blocked-embed-open-in-browser')),
      findsOneWidget,
    );
  });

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
