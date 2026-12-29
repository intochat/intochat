import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/runtime/host/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/shell/neuron_window_screen.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

final class _StaticChatRepo implements ScreenRepository {
  _StaticChatRepo(this.view);
  final PublishedScreenView view;

  @override
  Future<PublishedScreenView> readScreen(String appId) async => view;

  @override
  Future<PublishedScreenView> readChildScreen(
    String appId,
    String childPath,
  ) async => view;

  @override
  Future<void> dispatch(String appId, UiCommand command) async {}
}

PublishedScreenView _buildChatShellView() {
  return PublishedScreenView(
    generation: 1,
    title: 'IntoChat',
    root: UiNode.parse({
      'kind': 'splitPane',
      'ratio': 0.22,
      'leadingExtent': 264,
      'gap': 10,
      'shellFrame': true,
      'leading': {
        'kind': 'dockPanel',
        'key': 'dock:sidebar',
        'top': {
          'kind': 'column',
          'gap': 8,
          'padding': 12,
          'children': [
            {'kind': 'heading', 'value': 'IntoChat', 'level': 3},
            {
              'kind': 'button',
              'key': 'btn:new-chat',
              'label': 'New chat',
              'variant': 'secondary',
              'icon': 'plus',
            },
            {
              'kind': 'searchBox',
              'key': 'textbox:search-chats',
              'placeholder': 'Search chats…',
            },
            {'kind': 'text', 'value': 'HISTORY', 'tone': 'muted'},
          ],
        },
        'center': {
          'kind': 'scrollViewer',
          'key': 'sv:threads',
          'padding': 8,
          'child': {
            'kind': 'column',
            'gap': 4,
            'children': [
              {
                'kind': 'listItem',
                'key': 'thread:main',
                'title': 'Q4 Forecast',
                'icon': 'messages-square',
                'selected': true,
                'compact': true,
                'caretIndicator': true,
              },
            ],
          },
        },
        'bottom': {
          'kind': 'column',
          'gap': 4,
          'padding': 10,
          'children': [
            {'kind': 'divider'},
            {
              'kind': 'listItem',
              'key': 'btn:command-center',
              'title': 'Command Center',
              'trailingBadge': 'Ctrl + /',
              'compact': true,
            },
            {
              'kind': 'listItem',
              'key': 'btn:owner-profile',
              'title': 'Owner',
              'subtitle': 'Profile & Settings',
              'compact': true,
            },
          ],
        },
      },
      'trailing': {
        'kind': 'dockPanel',
        'key': 'dock:chat',
        'top': {
          'kind': 'headerBar',
          'key': 'header:chat',
          'title': 'Q4 Forecast',
          'actions': [
            {
              'kind': 'button',
              'key': 'btn:call-assistant',
              'label': 'Call Ino',
              'variant': 'secondary',
              'icon': 'phone',
              'size': 'sm',
            },
          ],
        },
        'center': {
          'kind': 'scrollViewer',
          'key': 'sv:timeline',
          'maxContentWidth': 760,
          'padding': 24,
          'child': {
            'kind': 'column',
            'gap': 18,
            'children': [
              {
                'kind': 'chatBubble',
                'key': 'msg:u1',
                'role': 'user',
                'text': 'Hey, who are you?',
              },
              {
                'kind': 'chatBubble',
                'key': 'msg:a1',
                'role': 'assistant',
                'text': 'Hello! I am Ino, your personal AI assistant.',
                'authorName': 'Ino',
                'modelLabel': 'IntoChat Auto',
                'copyText': 'Hello! I am Ino',
              },
            ],
          },
        },
        'bottom': {
          'kind': 'chatComposer',
          'key': 'composer:chat',
          'mode': 'idle',
          'placeholder': 'Ask Ino anything…',
          'modelLabel': 'IntoChat Auto',
          'maxWidth': 760,
        },
      },
    }),
  );
}

void main() {
  for (final theme in [IcThemeData.warmPaper(), IcThemeData.obsidianInk()]) {
    testWidgets(
      'ChatScreen neuron shell locks header top, composer bottom-centered, sidebar footer bottom (${theme.brightness})',
      (tester) async {
        tester.view.physicalSize = const Size(1280, 800);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.resetPhysicalSize);

        await tester.pumpWidget(
          Directionality(
            textDirection: TextDirection.ltr,
            child: IcTheme(
              data: theme,
              child: NeuronWindowScreen(
                appId: 'ino',
                repository: _StaticChatRepo(_buildChatShellView()),
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        final headerRect = tester.getRect(find.byType(IcHeaderBar));
        expect(headerRect.height, 52.0);
        expect(headerRect.top, lessThanOrEqualTo(20.0));

        final composerRect = tester.getRect(find.byType(IcChatComposer));
        expect(composerRect.bottom, greaterThanOrEqualTo(740.0));
        expect(composerRect.width, lessThanOrEqualTo(1040.0));

        final ownerFooterRect = tester.getRect(find.text('Profile & Settings'));
        expect(ownerFooterRect.bottom, greaterThanOrEqualTo(740.0));

        // Zero duplicate model selector triggers (only 1 'IntoChat Auto' in composer + 1 in assistant model footer).
        final composerAuto = find.descendant(
          of: find.byType(IcChatComposer),
          matching: find.text('IntoChat Auto'),
        );
        expect(composerAuto, findsOneWidget);

        // User chat bubble is right-aligned inside the conversation column.
        final userBubbleRect = tester.getRect(find.text('Hey, who are you?'));
        expect(userBubbleRect.right, greaterThan(headerRect.center.dx));

        expect(tester.takeException(), isNull);
      },
    );
  }
}
