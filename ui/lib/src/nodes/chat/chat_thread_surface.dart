import 'package:flutter/widgets.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../chat/conversation_view.dart';
import '../node_context.dart';

Widget renderChatThreadView(ChatThreadViewNode node, NodeContext ctx) {
  final props = ChatThreadProps.fromJson(ctx.childProps);
  final conversation = ConversationNode(
    key: node.key,
    messages: node.messages,
    composer: ComposerNode(
      key: node.composer.key,
      onSubmit: node.composer.onSubmit,
      placeholder: props.placeholder,
      enabled: props.canSend && props.isEnabled,
      activeModelLabel: props.activeModelLabel,
      activeProviderIcon: props.activeProviderIcon,
      dictation: props.dictation,
      activeContextLabel: props.activeContextLabel,
      onClearContext: null,
    ),
    waiting: props.waiting,
    status: props.status,
    error: props.error == null
        ? null
        : ErrorLineNode(
            what: props.error!.what,
            detail: props.error!.detail,
            action: props.error!.retry ? node.retry : null,
          ),
    stop: props.working ? node.stop : null,
    empty: node.messages.isEmpty && props.emptyText != null
        ? EmptyStateNode(title: props.emptyText!, body: null, suggestions: null)
        : null,
    automationName: props.automationName ?? node.key,
  );
  return ConversationView(
    node: conversation,
    ctx: ctx,
    title: props.title ?? props.automationName,
    models: props.models,
    activeModelId: props.activeModelId,
    selectModel: node.selectModel,
  );
}
