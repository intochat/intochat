import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/workspace/profile/account_profile_button.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  Widget wrap(Widget child) => MaterialApp(
    theme: UiTheme.light('warm-paper'),
    home: Scaffold(body: Center(child: child)),
  );

  testWidgets(
    'renders authenticated user chip, email, Personal Brain badge, Sign out, and hides workspace switcher for single brain',
    (tester) async {
      var signedOut = false;
      var openedApiKeys = false;
      var openedProfile = false;

      await tester.pumpWidget(
        wrap(
          AccountProfileButton(
            displayName: 'Volodymyr Horban',
            email: 'vhorb@intochat.io',
            principalId: 'ext-123456',
            activeBrainId: 'try-claimed-brain',
            isGuest: false,
            loadBrains: () async => const [
              BrainEntry(id: 'try-claimed-brain', kind: BrainKind.personal),
            ],
            onSelectBrain: (_) async {},
            onOpenProfile: () => openedProfile = true,
            onOpenSettings: () {},
            onOpenApiKeys: () => openedApiKeys = true,
            onOpenPalette: () {},
            onSignOut: () => signedOut = true,
          ),
        ),
      );

      expect(find.text('Volodymyr'), findsOneWidget);

      await tester.tap(find.byKey(const ValueKey('os-bar-account-chip')));
      await tester.pumpAndSettle();

      expect(find.text('Volodymyr Horban'), findsOneWidget);
      expect(find.text('vhorb@intochat.io'), findsOneWidget);
      expect(find.text('Personal Brain · Saved'), findsOneWidget);
      expect(find.text('Personal Profile & Posts'), findsOneWidget);
      expect(find.text('WORKSPACES'), findsNothing);
      expect(find.text('Switch account'), findsNothing);
      expect(find.text('Sign out'), findsOneWidget);

      await tester.tap(
        find.byKey(const ValueKey('account-popover-header-profile')),
      );
      await tester.pumpAndSettle();
      expect(openedProfile, isTrue);

      await tester.tap(find.byKey(const ValueKey('os-bar-account-chip')));
      await tester.pumpAndSettle();

      await tester.tap(find.byKey(const ValueKey('account-menu-api-keys')));
      await tester.pumpAndSettle();
      expect(openedApiKeys, isTrue);

      await tester.tap(find.byKey(const ValueKey('os-bar-account-chip')));
      await tester.pumpAndSettle();
      await tester.tap(find.byKey(const ValueKey('account-menu-sign-out')));
      await tester.pumpAndSettle();
      expect(signedOut, isTrue);
    },
  );

  testWidgets('shows real workspace switcher only when multiple brains exist', (
    tester,
  ) async {
    String? switchedTo;

    await tester.pumpWidget(
      wrap(
        AccountProfileButton(
          displayName: 'Alice Smith',
          email: 'alice@example.com',
          activeBrainId: 'brain-personal',
          isGuest: false,
          loadBrains: () async => const [
            BrainEntry(id: 'brain-personal', kind: BrainKind.personal),
            BrainEntry(id: 'brain-team', kind: BrainKind.circle),
          ],
          onSelectBrain: (id) async => switchedTo = id,
          onOpenSettings: () {},
          onOpenApiKeys: () {},
          onOpenPalette: () {},
          onSignOut: () {},
        ),
      ),
    );

    await tester.tap(find.byKey(const ValueKey('os-bar-account-chip')));
    await tester.pumpAndSettle();

    expect(find.text('WORKSPACES'), findsOneWidget);
    await tester.tap(find.byKey(const ValueKey('account-brain:brain-team')));
    await tester.pumpAndSettle();
    expect(switchedTo, 'brain-team');
  });

  testWidgets(
    'guest session shows Guest Brain status and Sign in / Save My Brain CTA instead of Sign out',
    (tester) async {
      var saveClicked = false;

      await tester.pumpWidget(
        wrap(
          AccountProfileButton(
            principalId: 'try-guest',
            activeBrainId: 'try-guest',
            isGuest: true,
            onOpenSettings: () {},
            onOpenApiKeys: () {},
            onOpenPalette: () {},
            onSaveBrain: () => saveClicked = true,
          ),
        ),
      );

      await tester.tap(find.byKey(const ValueKey('os-bar-account-chip')));
      await tester.pumpAndSettle();

      expect(find.text('Guest Brain · Temp RAM'), findsOneWidget);
      expect(find.text('Sign out'), findsNothing);
      await tester.tap(find.byKey(const ValueKey('account-menu-sign-in')));
      await tester.pumpAndSettle();
      expect(saveClicked, isTrue);
    },
  );
}
