import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/src/chat/conversation_view.dart';
import 'package:intochat_os_flutter_shell/src/composition/shell_activation.dart';
import 'package:intochat_os_flutter_shell/src/design/patterns/patterns.dart';
import 'package:intochat_os_flutter_shell/src/nodes/node_context.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_client.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/skill_bundle_card.dart';

Widget _wrap(Widget child) => MaterialApp(
  theme: ThemeData.dark(),
  home: Scaffold(body: child),
);

MessageNode _assistantMessage({
  required String id,
  String text = 'Weather in Kyiv is 18°C and sunny.',
  Map<String, dynamic>? error,
  Map<String, dynamic>? retry,
}) => MessageNode.fromJson({
  'id': id,
  'role': 'assistant',
  'text': text,
  'status': error != null ? 'failed' : 'completed',
  'model': 'local/qwen-14b',
  'modelLabel': 'Qwen 14B',
  'error': error,
  'retry': retry,
});

ConversationNode _conversationNode({
  required List<MessageNode> messages,
  ErrorLineNode? error,
}) => ConversationNode(
  key: 'conv-main',
  messages: messages,
  composer: ComposerNode.fromJson({
    'key': 'composer',
    'placeholder': 'Ask Ino…',
    'enabled': true,
    'activeModelLabel': 'Qwen 14B',
  }),
  waiting: null,
  empty: null,
  status: 'idle',
  stop: null,
  error: error,
  automationName: 'Conversation',
);

void main() {
  group('P4.1 Stall Recovery Card', () {
    test('detects timeout and stall errors', () {
      expect(
        ConversationView.isStallOrTimeoutError(
          const ErrorLineNode(
            what: 'Response did not arrive on time',
            detail: 'ai.resonance/main timed out',
            action: null,
          ),
        ),
        isTrue,
      );
      expect(
        ConversationView.isStallOrTimeoutError(
          const ErrorLineNode(
            what: 'Invalid API key',
            detail: '401 Unauthorized',
            action: null,
          ),
        ),
        isFalse,
      );
    });

    testWidgets(
      'renders dark utility card with Switch to Free Spark, Retry, and collapsed Details',
      (tester) async {
        final dispatched = <String>[];
        var retryTapped = false;
        const stallError = ErrorLineNode(
          what: 'Local model timed out after 120s',
          detail: 'Orleans.Runtime.ResponseTimeoutException: ai.resonance/main',
          action: null,
        );

        await tester.pumpWidget(
          _wrap(
            ConversationView(
              node: _conversationNode(messages: const [], error: stallError),
              ctx: NodeContext(
                view: 'local/apps/chat/view',
                send: (action) async {
                  dispatched.add('${action.toJson()}');
                  return null;
                },
              ),
              onErrorAction: () => retryTapped = true,
              models: [
                ModelChoice.fromJson({
                  'id': 'intochat/spark-free',
                  'label': 'Free Spark',
                }),
              ],
              selectModel: ModelSelectNode.fromJson({
                'onSubmit': {
                  'target': '.',
                  'signal': 'chat.selectModel',
                  'props': <String, dynamic>{},
                },
              }),
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.text('Local model took too long'), findsOneWidget);
        expect(find.text('Switch to Free Spark'), findsOneWidget);
        expect(find.text('Retry'), findsOneWidget);
        expect(find.text('Details'), findsOneWidget);
        expect(find.byKey(const ValueKey('stall-details-body')), findsNothing);

        // Expand collapsed Details
        await tester.tap(find.byKey(const ValueKey('stall-details-toggle')));
        await tester.pumpAndSettle();
        expect(find.byKey(const ValueKey('stall-details-body')), findsOneWidget);
        expect(
          find.textContaining('ResponseTimeoutException'),
          findsOneWidget,
        );

        // Tap Switch to Free Spark
        await tester.tap(find.byKey(const ValueKey('stall-switch-to-spark')));
        await tester.pumpAndSettle();
        expect(dispatched, isNotEmpty);
        expect(dispatched.first, contains('intochat/spark-free'));

        // Tap Retry
        await tester.tap(find.byKey(const ValueKey('stall-retry')));
        await tester.pumpAndSettle();
        expect(retryTapped, isTrue);
      },
    );
  });

  group('P4.4 Inline GiReceipt Controls & SkillBundleCard', () {
    testWidgets(
      'shows Do it differently (-1.0f inhibit) and Export skill (CreatorApp) on GiReceipt reply',
      (tester) async {
        final neuronCalls = <String>[];
        final activations = <ShellActivation>[];
        final commands = <String>[];

        const receipt = UiGiTurnReceipt(
          turnId: 'turn-42',
          usedSystemOneFastPath: true,
          activeVennHeadId: 'skill.weather-brief',
          selectedRoute: 'weather.brief',
          gateLatencyMs: 0.4,
          wokenZettelCount: 2,
          estimatedTokensOffloaded: 420,
          outcomeStatus: 'Positive',
        );

        final msg = _assistantMessage(
          id: 'msg-42',
          retry: {
            'key': 'regenerate:msg-42',
            'label': 'Regenerate',
            'enabled': true,
            'command': {
              'target': '.',
              'signal': 'chat.regenerate',
              'props': {'id': 'msg-42'},
            },
          },
        );

        await tester.pumpWidget(
          _wrap(
            ConversationView(
              node: _conversationNode(messages: [msg]),
              giReceipts: const {'msg-42': receipt},
              ctx: NodeContext(
                view: 'local/apps/chat/view',
                send: (action) async {
                  commands.add('${action.toJson()}');
                  return null;
                },
                callNeuron: (neuron, key, method, args) async {
                  neuronCalls.add('$neuron/$key.$method($args)');
                  return null;
                },
                onActivate: activations.add,
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.text('Learned · 0 tokens'), findsOneWidget);
        expect(find.text('Do it differently'), findsOneWidget);
        expect(find.text('Export skill'), findsOneWidget);

        // Trigger 1-turn -1.0f inhibition + LLM re-run
        await tester.tap(
          find.byKey(const ValueKey('gi-receipt-inhibit:msg-42')),
        );
        await tester.pumpAndSettle();
        expect(
          neuronCalls,
          contains(
            'ai.decision-gate/main.InhibitSkillHeadAsync([skill.weather-brief, true])',
          ),
        );
        expect(commands.any((c) => c.contains('chat.regenerate')), isTrue);

        // Trigger 1-click Export skill -> CreatorApp pre-filled
        await tester.tap(
          find.byKey(const ValueKey('gi-receipt-export:msg-42')),
        );
        await tester.pumpAndSettle();
        expect(activations, hasLength(1));
        final act = activations.single as WorkspaceAppActivation;
        expect(act.application, 'creator');
        expect(act.operation, 'open');
        expect(act.input, 'export-skill:skill.weather-brief');
      },
    );

    testWidgets(
      'SkillBundleCard renders quiet Do it differently and Export skill actions',
      (tester) async {
        RichEmbedDto? inhibited;
        RichEmbedDto? exported;
        const embed = RichEmbedDto(
          kind: RichEmbedKind.skillBundle,
          title: 'Weather Brief',
          subtitle: '0-token deterministic weather skill',
          targetId: 'weather-brief',
          casSha256: 'abcdef1234567890',
        );

        await tester.pumpWidget(
          _wrap(
            SkillBundleCard(
              embed: embed,
              onDoItDifferently: (e) => inhibited = e,
              onExportSkill: (e) => exported = e,
            ),
          ),
        );
        await tester.pumpAndSettle();

        await tester.tap(
          find.byKey(const ValueKey('skill-bundle-inhibit:weather-brief')),
        );
        await tester.tap(
          find.byKey(const ValueKey('skill-bundle-export:weather-brief')),
        );
        await tester.pumpAndSettle();

        expect(inhibited?.targetId, 'weather-brief');
        expect(exported?.targetId, 'weather-brief');
      },
    );
  });
}
