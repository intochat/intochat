import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import 'package:intochat_os_flutter_shell/src/core/ui_text_helpers.dart';
import 'package:intochat_os_flutter_shell/src/theme/colors/ui_colors.dart';
import 'package:intochat_os_flutter_shell/src/theme/tokens/ui_tones.dart'
    show UiNodeTone;
import 'package:intochat_os_flutter_shell/src/theme/mix/ui_theme.dart';
import 'package:intochat_os_flutter_shell/src/theme/tokens/ui_tokens.dart';
import 'package:intochat_os_flutter_shell/src/primitives/primitives.dart';
import 'package:intochat_os_flutter_shell/src/primitives/controls/ui_tag.dart';
import 'package:intochat_os_flutter_shell/src/primitives/media/ui_avatar.dart';
import 'package:intochat_os_flutter_shell/src/primitives/text/ui_markdown.dart';

part 'conversation_patterns_receipt.dart';
part 'conversation_patterns_chrome.dart';

const double kUiConversationColumn = 760;
const double kUiAssistantTextWidth = 680;

class UiMessageFrame extends StatelessWidget {
  const UiMessageFrame({super.key, required this.isMine, required this.child});

  final bool isMine;
  final Widget child;

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.symmetric(horizontal: 24, vertical: 14),
    child: Center(
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: kUiConversationColumn),
        child: Align(
          alignment: isMine ? Alignment.centerRight : Alignment.centerLeft,
          child: child,
        ),
      ),
    ),
  );
}

class UiUserBubble extends StatelessWidget {
  const UiUserBubble({super.key, required this.child});

  final Widget child;

  static TextStyle textStyleOf(BuildContext context) {
    final c = UiColors.of(context);
    return UiType.textStyle(14, color: c.userText, height: 1.5);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return LayoutBuilder(
      builder: (context, box) => ConstrainedBox(
        constraints: BoxConstraints(
          maxWidth: box.maxWidth.isFinite ? box.maxWidth * 0.78 : 560,
        ),
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 12),
          decoration: BoxDecoration(
            color: c.userBubble,
            border: c.isDark ? Border.all(color: c.borderHairline) : null,
            borderRadius: const BorderRadius.only(
              topLeft: Radius.circular(UiRadius.bubble),
              topRight: Radius.circular(UiRadius.bubble),
              bottomLeft: Radius.circular(UiRadius.bubble),
              bottomRight: Radius.circular(6),
            ),
          ),
          child: DefaultTextStyle.merge(
            style: textStyleOf(context),
            child: child,
          ),
        ),
      ),
    );
  }
}

@immutable
class UiGiTurnReceipt {
  const UiGiTurnReceipt({
    this.turnId = '',
    this.timestampUtc,
    this.usedSystemOneFastPath = false,
    this.executionPath = 'system-2-assisted',
    this.decisionGateMode = 'Abstain',
    this.activeVennHeadId,
    this.selectedRoute = 'none',
    this.confidence = 0.0,
    this.gateLatencyMs = 0.0,
    this.wokenZettelCount = 0,
    this.wokenZettelIds = const [],
    this.storedEntityIds = const [],
    this.estimatedTokensOffloaded = 0,
    this.activeSkillIds = const [],
    this.outcomeStatus = 'Pending',
    this.triggeredRecompile = false,
    this.autoCompileVersion = 0,
  });

  final String turnId;
  final DateTime? timestampUtc;
  final bool usedSystemOneFastPath;
  final String executionPath;
  final String decisionGateMode;
  final String? activeVennHeadId;
  final String selectedRoute;
  final double confidence;
  final double gateLatencyMs;
  final int wokenZettelCount;
  final List<String> wokenZettelIds;
  final List<String> storedEntityIds;
  final int estimatedTokensOffloaded;
  final List<String> activeSkillIds;
  final String outcomeStatus;
  final bool triggeredRecompile;
  final int autoCompileVersion;
}

class UiMessageAction {
  const UiMessageAction({
    required this.icon,
    required this.hint,
    required this.onTap,
    this.key,
  });

  final IconData icon;
  final String hint;
  final VoidCallback onTap;
  final Key? key;
}

class UiAssistantMessage extends StatefulWidget {
  const UiAssistantMessage({
    super.key,
    required this.body,
    this.above = const [],
    this.below = const [],
    this.model,
    this.modelIcon,
    this.modelKey,
    this.giReceipt,
    this.actions = const [],
    this.keepActionsVisible = false,
  });

  final Widget body;

  final List<Widget> above;

  final List<Widget> below;
  final String? model;

  final Widget? modelIcon;
  final Key? modelKey;

  final UiGiTurnReceipt? giReceipt;
  final List<UiMessageAction> actions;
  final bool keepActionsVisible;

  static TextStyle textStyleOf(BuildContext context) =>
      UiType.textStyle(14, color: UiColors.of(context).textBody, height: 1.6);

  @override
  State<UiAssistantMessage> createState() => _UiAssistantMessageState();
}

class _UiAssistantMessageState extends State<UiAssistantMessage> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final touch = MediaQuery.sizeOf(context).width < UiBreakpoints.compact;
    final model = widget.model?.trim();
    final showFooter =
        (model != null && model.isNotEmpty) ||
        widget.actions.isNotEmpty ||
        widget.giReceipt != null;
    return MouseRegion(
      onEnter: (_) => setState(() => _hover = true),
      onExit: (_) => setState(() => _hover = false),
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: kUiAssistantTextWidth),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: [
            for (final w in widget.above) ...[w, const SizedBox(height: 8)],
            DefaultTextStyle.merge(
              style: UiAssistantMessage.textStyleOf(context),
              child: widget.body,
            ),
            for (final w in widget.below) ...[const SizedBox(height: 10), w],
            if (showFooter) ...[
              const SizedBox(height: 6),
              SizedBox(
                height: 28,
                child: Row(
                  children: [
                    if (model != null && model.isNotEmpty)
                      Flexible(
                        child: Row(
                          key: widget.modelKey,
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            if (widget.modelIcon != null) ...[
                              widget.modelIcon!,
                              const SizedBox(width: 6),
                            ],
                            Flexible(
                              child: Text(
                                model,
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                                style: UiType.textStyle(12, color: c.textMuted),
                              ),
                            ),
                          ],
                        ),
                      ),
                    const Spacer(),
                    AnimatedOpacity(
                      duration: UiMotionTokens.fast,
                      opacity: touch || _hover || widget.keepActionsVisible
                          ? 1
                          : 0,
                      alwaysIncludeSemantics: true,
                      child: Row(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          if (widget.giReceipt != null) ...[
                            _GiReceiptMicroPill(receipt: widget.giReceipt!),
                            if (widget.actions.isNotEmpty)
                              const SizedBox(width: 4),
                          ],
                          for (final a in widget.actions)
                            UiIconBtn(
                              key: a.key,
                              icon: a.icon,
                              hint: a.hint,
                              iconSize: 14,
                              onTap: a.onTap,
                            ),
                        ],
                      ),
                    ),
                  ],
                ),
              ),
            ],
          ],
        ),
      ),
    );
  }
}
