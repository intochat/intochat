import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../components/browser/ui_web_browser.dart';
import '../../components/image/ui_image.dart';
import '../../components/json/ui_json_tree.dart';
import '../../design/patterns/conversation_patterns.dart' show UiStatusWord;
import '../../primitives/primitives.dart';
import '../../wire/wire.dart';
import '../node_context.dart';

Widget renderBadge(BadgeNode node, NodeContext ctx) => node.word
    ? UiStatusWord(tone: nodeToneOf(node.tone), label: node.label)
    : UiBadge.fromWire(
        label: node.label,
        tone: node.tone,
        icon: node.icon,
        statusBadge: true,
      );

// --- src/nodes/tag_pill.dart ---
Widget renderTagPill(TagPillNode node, NodeContext ctx) => UiBadge.fromWire(
  label: node.label,
  tone: nodeToneOf(node.tone),
  icon: node.icon,
);

// --- src/nodes/key_cap.dart ---
Widget renderKeyCap(KeyCapNode node, NodeContext ctx) =>
    UiKeyCap(keys: node.keys, flat: node.flat);

// --- src/nodes/image.dart ---
Widget renderImage(ImageNode node, NodeContext ctx) => UiImageViewer(
  url: node.url,
  caption: node.caption,
  height: node.height,
  fit: switch (node.fit) {
    ImageFit.contain => BoxFit.contain,
    ImageFit.cover => BoxFit.cover,
  },
);

// --- src/nodes/json_tree.dart ---
Widget renderJsonTree(JsonTreeNode node, NodeContext ctx) =>
    UiJsonTree(title: node.title, json: node.json);

// --- src/nodes/web_browser.dart ---
Widget renderWebBrowser(WebBrowserNode node, NodeContext ctx) => Semantics(
  container: true,
  explicitChildNodes: true,
  label: controlNameOf(node.automationName, node.title ?? node.key, node.key),
  child: LayoutBuilder(
    builder: (context, constraints) {
      final effectiveHeight =
          constraints.hasBoundedHeight && constraints.maxHeight.isFinite
          ? constraints.maxHeight
          : node.height.clamp(160.0, 1600.0);
      return UiWebBrowser(
        key: ValueKey('browser:${node.key}:${node.url}'),
        part: UiWebBrowserPart(
          name: '${ctx.view}#${node.key}',
          uri: node.url,
          title: node.title ?? node.url,
        ),
        height: effectiveHeight,
        chrome: node.chrome,
        embedBlocked: node.embedBlocked,
      );
    },
  ),
);

// --- src/nodes/lottie.dart ---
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

// --- src/nodes/code_block.dart ---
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

// --- src/nodes/mastery_badge.dart ---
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
