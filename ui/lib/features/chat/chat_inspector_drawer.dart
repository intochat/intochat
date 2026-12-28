import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_models.dart';
import 'package:intochat_os_flutter_shell/theme.dart';

/// Conversation-contextual Right Inspector Drawer (MAF DevUI-grade Tool Trace & Artifacts).
final class ChatInspectorDrawer extends StatelessWidget {
  const ChatInspectorDrawer({
    super.key,
    required this.messages,
    required this.streamTools,
    required this.streamThinking,
    required this.onOpenApp,
    required this.onClose,
  });

  final List<ChatMessageItem> messages;
  final List<ChatToolCallItem> streamTools;
  final String streamThinking;
  final ValueChanged<String> onOpenApp;
  final VoidCallback onClose;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final allTools = <ChatToolCallItem>[
      for (final m in messages) ...m.toolCalls,
      ...streamTools,
    ];
    final allLinks = <ChatHyperlinkItem>[
      for (final m in messages) ...m.hyperlinks,
    ];
    final paneRadius = BorderRadius.circular(t.radii.shellPane);

    return ClipRRect(
      borderRadius: paneRadius,
      child: Container(
        width: 340,
        decoration: BoxDecoration(
          color: t.colors.vellumSidebar,
          borderRadius: paneRadius,
          border: Border.all(color: t.colors.borderSpecular),
        ),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Container(
              height: 52,
              padding: EdgeInsets.symmetric(horizontal: t.space.p14),
              decoration: BoxDecoration(
                border: Border(bottom: BorderSide(color: t.colors.border)),
              ),
              child: Row(
                spacing: t.space.p8,
                children: [
                  IcIcon(name: 'terminal', size: 15, color: t.colors.accent),
                  Expanded(
                    child: Text(
                      'Agent Trace & Artifacts',
                      style: t.type.bodyStrong,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                    ),
                  ),
                  IcIconButton(
                    icon: 'x',
                    tooltip: 'Close Inspector',
                    size: 28,
                    onPressed: onClose,
                  ),
                ],
              ),
            ),
            Expanded(
              child: SelectableRegion(
                selectionControls: emptyTextSelectionControls,
                child: ListView(
                  padding: EdgeInsets.all(t.space.p14),
                  children: [
                    if (allLinks.isNotEmpty) ...[
                      Text('ARTIFACTS & FILES', style: t.type.captionStrong),
                      SizedBox(height: t.space.p8),
                      Wrap(
                        spacing: t.space.p6,
                        runSpacing: t.space.p6,
                        children: [
                          for (final link in allLinks)
                            IcButton(
                              label: link.label,
                              icon: 'external-link',
                              size: IcControlSize.sm,
                              tone: IcButtonTone.secondary,
                              onPressed: () {
                                final app =
                                    link.appIcon != null &&
                                        link.appIcon!.isNotEmpty
                                    ? link.appIcon!
                                    : 'gridcraft';
                                final target =
                                    link.targetUri != null &&
                                        link.targetUri!.isNotEmpty
                                    ? '$app?doc=${Uri.encodeComponent(link.targetUri!)}'
                                    : app;
                                onOpenApp(target);
                              },
                            ),
                        ],
                      ),
                      SizedBox(height: t.space.p16),
                    ],
                    Text(
                      'TOOL CALLS (${allTools.length})',
                      style: t.type.captionStrong,
                    ),
                    SizedBox(height: t.space.p8),
                    if (allTools.isEmpty)
                      Text(
                        'No tool calls in this conversation yet. Ask the assistant to open a file or run a tool.',
                        style: t.type.caption,
                      )
                    else
                      Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        spacing: t.space.p8,
                        children: [
                          for (final tool in allTools)
                            IcToolCallCard(
                              toolName: tool.toolName,
                              status: tool.status,
                              outputPreview: tool.outputPreview,
                            ),
                        ],
                      ),
                    if (streamThinking.isNotEmpty) ...[
                      SizedBox(height: t.space.p16),
                      Text('LIVE REASONING', style: t.type.captionStrong),
                      SizedBox(height: t.space.p8),
                      IcThinkingTraceCard(
                        text: streamThinking,
                        isStreaming: true,
                      ),
                    ],
                  ],
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}
