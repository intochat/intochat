import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../../workspace/codebase/mastery_badge.dart';
import '../../components/code/code_feature_block.dart';
import 'image_node_view.dart';
import 'json_tree_node_view.dart';

import 'package:intochat_os_flutter_shell/src/chat/patterns/conversation_patterns.dart'
    show UiStatusWord;

import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../core/node_parsers.dart';
import '../node_context.dart';

Widget renderBadge(BadgeNode node, NodeContext ctx) => node.word
    ? UiStatusWord(tone: nodeToneOf(node.tone), label: node.label)
    : UiBadge.fromWire(
        label: node.label,
        tone: node.tone,
        icon: node.icon,
        statusBadge: true,
      );

Widget renderTagPill(TagPillNode node, NodeContext ctx) => UiBadge.fromWire(
  label: node.label,
  tone: nodeToneOf(node.tone),
  icon: node.icon,
);

Widget renderKeyCap(KeyCapNode node, NodeContext ctx) =>
    UiKeyCap(keys: node.keys, flat: node.flat);

Widget renderImage(ImageNode node, NodeContext ctx) => ImageNodeView(
  url: node.url,
  caption: node.caption,
  height: node.height,
  fit: switch (node.fit) {
    ImageFit.contain => BoxFit.contain,
    ImageFit.cover => BoxFit.cover,
  },
);

Widget renderJsonTree(JsonTreeNode node, NodeContext ctx) =>
    JsonTreeNodeView(title: node.title, json: node.json);

Widget renderWebBrowser(WebBrowserNode node, NodeContext ctx) {
  final title = (node.title != null && node.title!.trim().isNotEmpty)
      ? node.title!.trim()
      : node.url;
  return Semantics(
    container: true,
    explicitChildNodes: true,
    label: controlNameOf(node.automationName, node.title ?? node.key, node.key),
    child: LayoutBuilder(
      builder: (context, constraints) {
        final effectiveHeight =
            constraints.hasBoundedHeight && constraints.maxHeight.isFinite
            ? constraints.maxHeight
            : node.height.clamp(160.0, 1600.0);
        final c = UiColors.of(context);
        return SizedBox(
          key: ValueKey('browser:${node.key}:${node.url}'),
          width: constraints.hasBoundedWidth && constraints.maxWidth.isFinite
              ? constraints.maxWidth
              : null,
          height: effectiveHeight,
          child: Center(
            child: Padding(
              padding: const EdgeInsets.all(16),
              child: Text(
                title,
                textAlign: TextAlign.center,
                style: UiType.textStyle(
                  14,
                  weight: FontWeight.w600,
                  color: c.textStrong,
                ),
              ),
            ),
          ),
        );
      },
    ),
  );
}

Widget renderLottie(LottieNode node, NodeContext ctx) => UiLottie(
  asset: node.asset,
  width: node.width,
  height: node.height,
  loop: node.loop,
  autoplay: node.autoplay,
  speed: node.speed,
  fallbackIcon: node.fallbackIcon,
  semanticsLabel: node.automationName,
);

Widget renderCodeBlock(CodeBlockNode node, NodeContext ctx) =>
    UiCodeFeatureBlock(
      code: node.code,
      language: node.language,
      title: node.title,
      showLineNumbers: node.showLineNumbers,
      allowCopy: node.allowCopy,
      maxHeight: node.maxHeight,
      automationName: node.automationName,
    );

Widget renderMasteryBadge(MasteryBadgeNode node, NodeContext ctx) =>
    UiMasteryBadge(
      label: node.label,
      passRate: node.passRate,
      ece: node.ece,
      state: node.state,
      bddPassed: node.bddPassed,
      bddTotal: node.bddTotal,
      automationName: node.automationName,
    );
