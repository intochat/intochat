import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/src/chat/conversation_view.dart';
import 'package:intochat_os_flutter_shell/src/generated/node_models.dart';
import 'package:intochat_os_flutter_shell/src/nodes/node_context.dart';
import 'package:intochat_os_flutter_shell/src/nodes/pattern_nodes.dart';

Widget _wrap(Widget child, {Size size = const Size(720, 540)}) {
  return MaterialApp(
    theme: ThemeData.dark(),
    home: Scaffold(
      body: SizedBox(
        width: size.width,
        height: size.height,
        child: child,
      ),
    ),
  );
}

NodeContext _testContext() => NodeContext(
      view: 'local/apps/settings/view',
      send: (_) async => null,
    );

SettingsPageNode _buildApiKeysPage() {
  const providers = [
    ('Anthropic', 'Claude Sonnet & Opus models'),
    ('OpenAI', 'GPT-5 & reasoning models'),
    ('Google Gemini', 'Gemini Pro, Flash, TTS & Live models'),
    ('OpenRouter', 'DeepSeek, Qwen, GLM, Kimi & MiniMax models'),
    ('xAI', 'Grok models'),
    ('Brave Search', 'Web search for agents'),
    ('Tavily', 'Web search for agents'),
  ];
  return SettingsPageNode(
    key: 'keys',
    title: 'API keys',
    line:
        'Use your own provider keys in your encrypted vault, or rely on workspace-managed credentials.',
    backLabel: null,
    back: null,
    meta: null,
    trailing: null,
    danger: false,
    automationName: 'API keys',
    sections: [
      SettingsSectionNode(
        key: 'vault-keys',
        label: 'Provider keys',
        trailing: null,
        description: null,
        flat: false,
        automationName: 'Provider keys',
        children: [
          for (final (name, detail) in providers)
            SettingRowNode(
              key: 'keys:$name',
              label: name,
              help: detail,
              icon: null,
              tag: null,
              control: null,
              automationName: name,
              below: TextNode(
                value: 'Inline key input for $name',
                tone: 'body',
                size: 13.0,
                mono: false,
                tabular: false,
              ),
            ),
        ],
      ),
    ],
  );
}

void main() {
  testWidgets(
    'SettingsPageNode (API keys) renders without RenderFlex overflow at cramped 720x540',
    (tester) async {
      final errors = <FlutterErrorDetails>[];
      final prev = FlutterError.onError;
      FlutterError.onError = errors.add;
      addTearDown(() => FlutterError.onError = prev);

      await tester.pumpWidget(
        _wrap(
          renderSettingsPage(_buildApiKeysPage(), _testContext()),
          size: const Size(720, 540),
        ),
      );
      await tester.pumpAndSettle();

      expect(
        errors.where((e) => e.toString().contains('overflowed')),
        isEmpty,
        reason: 'SettingsPageNode must never overflow at cramped desktop sizes',
      );
      expect(find.byType(SingleChildScrollView), findsOneWidget);
      expect(find.text('API keys'), findsOneWidget);
    },
  );

  testWidgets(
    'ConversationView renders without RenderFlex overflow when cramped to 720x160',
    (tester) async {
      final errors = <FlutterErrorDetails>[];
      final prev = FlutterError.onError;
      FlutterError.onError = errors.add;
      addTearDown(() => FlutterError.onError = prev);

      final node = ConversationNode.fromJson(const {
        'type': 'conversation',
        'key': 'conversation',
        'messages': <Object>[],
        'composer': <String, Object?>{
          'type': 'composer',
          'key': 'composer',
          'placeholder': 'Ask Ino…',
        },
      });

      await tester.pumpWidget(
        _wrap(
          ConversationView(
            node: node,
            ctx: _testContext(),
            title: 'Ino',
            presence: 'online',
            avatarKind: 'agent',
          ),
          size: const Size(720, 160),
        ),
      );
      await tester.pumpAndSettle();

      expect(
        errors.where((e) => e.toString().contains('overflowed')),
        isEmpty,
        reason: 'ConversationView must never overflow its header when cramped',
      );
      expect(find.text('Ino'), findsOneWidget);
    },
  );
}
