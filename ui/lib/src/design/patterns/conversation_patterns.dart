import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../wire/wire.dart' show UiNodeTone;
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../primitives/primitives.dart';
import 'controls.dart';
import 'ui_avatar.dart';
import 'ui_markdown.dart';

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

class _GiReceiptMicroPill extends StatefulWidget {
  const _GiReceiptMicroPill({required this.receipt});

  final UiGiTurnReceipt receipt;

  @override
  State<_GiReceiptMicroPill> createState() => _GiReceiptMicroPillState();
}

class _GiReceiptMicroPillState extends State<_GiReceiptMicroPill> {
  final OverlayPortalController _portal = OverlayPortalController();
  final LayerLink _link = LayerLink();

  static String _formatLatencyMs(double ms) {
    if (ms <= 0) return '0';
    if (ms == ms.roundToDouble()) return '${ms.round()}';
    return ms.toStringAsFixed(1);
  }

  static String? _routeLabel(UiGiTurnReceipt r) {
    final head = r.activeVennHeadId?.trim();
    final route = r.selectedRoute.trim();
    final hasHead = head != null && head.isNotEmpty;
    final hasRoute = route.isNotEmpty && route != 'none';
    if (hasHead && hasRoute) return '$head -> $route';
    if (hasHead) return head;
    if (hasRoute) return route;
    return null;
  }

  (IconData, Color, Color) _outcomeStyle(UiColors c, String status) {
    return switch (status.trim().toLowerCase()) {
      'positive' => (LucideIcons.circleCheck, c.done, c.doneBg),
      'negative' => (LucideIcons.circleAlert, c.error, c.errorBg),
      _ => (LucideIcons.circleDashed, c.textMuted, c.surfaceCard),
    };
  }

  Widget _buildPopover(BuildContext context) {
    final c = UiColors.of(context);
    final r = widget.receipt;
    final pathLabel = r.usedSystemOneFastPath ? 'System-1' : 'System-2';
    final pathIcon = r.usedSystemOneFastPath
        ? LucideIcons.zap
        : LucideIcons.cpu;
    final pathColor = r.usedSystemOneFastPath ? c.done : c.accent;
    final pathBg = r.usedSystemOneFastPath ? c.doneBg : c.accentTint;
    final routeSummary = _routeLabel(r);
    final latencyText = '${_formatLatencyMs(r.gateLatencyMs)} ms';
    final zettelLabel =
        '${r.wokenZettelCount} ${r.wokenZettelCount == 1 ? 'Zettel' : 'Zettels'}';
    final offloadLabel = '${r.estimatedTokensOffloaded} tokens offloaded';
    final outcomeStatus = r.outcomeStatus.trim().isEmpty
        ? 'Pending'
        : r.outcomeStatus.trim();
    final (outcomeIcon, outcomeFg, outcomeBg) = _outcomeStyle(c, outcomeStatus);
    final hasTurnKey = r.turnId.isNotEmpty;

    return Stack(
      children: [
        Positioned.fill(
          child: GestureDetector(
            behavior: HitTestBehavior.translucent,
            onTap: _portal.hide,
          ),
        ),
        CompositedTransformFollower(
          link: _link,
          showWhenUnlinked: false,
          targetAnchor: Alignment.topRight,
          followerAnchor: Alignment.bottomRight,
          offset: const Offset(0, -6),
          child: Material(
            color: Colors.transparent,
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 420),
              child: Container(
                key: hasTurnKey
                    ? ValueKey('gi-receipt-details:${r.turnId}')
                    : null,
                padding: const EdgeInsets.all(12),
                decoration: BoxDecoration(
                  color: c.surfaceElevated,
                  borderRadius: BorderRadius.circular(UiRadius.sm),
                  border: Border.all(color: c.borderHairline),
                ),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Wrap(
                      spacing: 8,
                      runSpacing: 4,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      children: [
                        Container(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 6,
                            vertical: 2,
                          ),
                          decoration: BoxDecoration(
                            color: pathBg,
                            borderRadius: BorderRadius.circular(UiRadius.xs),
                            border: Border.all(
                              color: pathColor.withValues(alpha: 0.28),
                            ),
                          ),
                          child: Row(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              Icon(pathIcon, size: 11, color: pathColor),
                              const SizedBox(width: 4),
                              Text(
                                pathLabel,
                                style: UiType.tabularStyle(
                                  11.5,
                                  weight: FontWeight.w600,
                                  color: pathColor,
                                ),
                              ),
                            ],
                          ),
                        ),
                        if (routeSummary != null)
                          Text(
                            routeSummary,
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: UiType.tabularStyle(
                              11.5,
                              weight: FontWeight.w500,
                              color: c.textBody,
                            ),
                          ),
                        Text(
                          zettelLabel,
                          style: UiType.tabularStyle(11.5, color: c.textMuted),
                        ),
                        Text(
                          latencyText,
                          style: UiType.tabularStyle(11.5, color: c.textMuted),
                        ),
                        Text(
                          offloadLabel,
                          style: UiType.tabularStyle(11.5, color: c.textMuted),
                        ),
                        Container(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 6,
                            vertical: 2,
                          ),
                          decoration: BoxDecoration(
                            color: outcomeBg,
                            borderRadius: BorderRadius.circular(UiRadius.xs),
                            border: Border.all(color: c.borderHairline),
                          ),
                          child: Row(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              Icon(outcomeIcon, size: 11, color: outcomeFg),
                              const SizedBox(width: 4),
                              Text(
                                outcomeStatus,
                                style: UiType.tabularStyle(
                                  11.5,
                                  weight: FontWeight.w500,
                                  color: outcomeFg,
                                ),
                              ),
                            ],
                          ),
                        ),
                        if (r.triggeredRecompile)
                          Container(
                            key: hasTurnKey
                                ? ValueKey('gi-receipt-recompile:${r.turnId}')
                                : null,
                            padding: const EdgeInsets.symmetric(
                              horizontal: 6,
                              vertical: 2,
                            ),
                            decoration: BoxDecoration(
                              color: c.accentTint,
                              borderRadius: BorderRadius.circular(UiRadius.xs),
                              border: Border.all(
                                color: c.accent.withValues(alpha: 0.35),
                              ),
                            ),
                            child: Row(
                              mainAxisSize: MainAxisSize.min,
                              children: [
                                Icon(
                                  LucideIcons.refreshCw,
                                  size: 10.5,
                                  color: c.accent,
                                ),
                                const SizedBox(width: 4),
                                Text(
                                  'v${r.autoCompileVersion}',
                                  style: UiType.tabularStyle(
                                    11.5,
                                    weight: FontWeight.w600,
                                    color: c.accent,
                                  ),
                                ),
                              ],
                            ),
                          ),
                      ],
                    ),
                    const SizedBox(height: 8),
                    Container(height: 1, color: c.borderHairline),
                    const SizedBox(height: 8),
                    _GiDetailRow(
                      label: 'Execution',
                      value:
                          '${r.executionPath} · Gate: ${r.decisionGateMode} · '
                          'Confidence: ${(r.confidence * 100).clamp(0, 100).toStringAsFixed(0)}%',
                    ),
                    const SizedBox(height: 4),
                    _GiDetailRow(
                      label: 'Policy',
                      value:
                          'Head: ${r.activeVennHeadId?.trim().isNotEmpty == true ? r.activeVennHeadId!.trim() : 'none'} · '
                          'Route: ${r.selectedRoute}',
                    ),
                    if (r.triggeredRecompile) ...[
                      const SizedBox(height: 4),
                      _GiDetailRow(
                        label: 'Compiler',
                        value: 'Recompiled (v${r.autoCompileVersion})',
                      ),
                    ],
                    if (r.turnId.isNotEmpty) ...[
                      const SizedBox(height: 4),
                      _GiDetailRow(label: 'Turn', value: r.turnId),
                    ],
                    if (r.wokenZettelIds.isNotEmpty) ...[
                      const SizedBox(height: 8),
                      _GiIdGroup(
                        label: 'Woken Zettels',
                        ids: r.wokenZettelIds,
                        icon: LucideIcons.layers,
                      ),
                    ],
                    if (r.storedEntityIds.isNotEmpty) ...[
                      const SizedBox(height: 8),
                      _GiIdGroup(
                        label: 'Stored Entities',
                        ids: r.storedEntityIds,
                        icon: LucideIcons.database,
                      ),
                    ],
                    if (r.activeSkillIds.isNotEmpty) ...[
                      const SizedBox(height: 8),
                      _GiIdGroup(
                        label: 'Active Skills',
                        ids: r.activeSkillIds,
                        icon: LucideIcons.sparkles,
                      ),
                    ],
                  ],
                ),
              ),
            ),
          ),
        ),
      ],
    );
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final r = widget.receipt;
    final pathLabel = r.usedSystemOneFastPath ? 'S1' : 'S2';
    final pathIcon = r.usedSystemOneFastPath
        ? LucideIcons.zap
        : LucideIcons.cpu;
    final hasTurnKey = r.turnId.isNotEmpty;

    return CompositedTransformTarget(
      link: _link,
      child: OverlayPortal(
        controller: _portal,
        overlayChildBuilder: _buildPopover,
        child: Semantics(
          button: true,
          expanded: _portal.isShowing,
          label:
              'GI Receipt ${r.usedSystemOneFastPath ? 'System-1' : 'System-2'}',
          child: MouseRegion(
            cursor: SystemMouseCursors.click,
            child: GestureDetector(
              key: hasTurnKey
                  ? ValueKey('gi-receipt-toggle:${r.turnId}')
                  : null,
              behavior: HitTestBehavior.opaque,
              onTap: _portal.toggle,
              child: Container(
                key: hasTurnKey ? ValueKey('gi-receipt:${r.turnId}') : null,
                padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 2),
                decoration: BoxDecoration(
                  color: c.surfaceSunk,
                  borderRadius: BorderRadius.circular(UiRadius.pill),
                  border: Border.all(color: c.borderHairline),
                ),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Icon(pathIcon, size: 10.5, color: c.textMuted),
                    const SizedBox(width: 3),
                    Text(
                      pathLabel,
                      style: UiType.tabularStyle(
                        11,
                        weight: FontWeight.w500,
                        color: c.textMuted,
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}

class _GiDetailRow extends StatelessWidget {
  const _GiDetailRow({required this.label, required this.value});

  final String label;
  final String value;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Row(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        SizedBox(
          width: 72,
          child: Text(
            label,
            style: UiType.textStyle(
              11.5,
              weight: FontWeight.w600,
              color: c.textMuted,
            ),
          ),
        ),
        const SizedBox(width: 6),
        Expanded(
          child: Text(
            value,
            style: UiType.tabularStyle(11.5, color: c.textBody, height: 1.35),
          ),
        ),
      ],
    );
  }
}

class _GiIdGroup extends StatelessWidget {
  const _GiIdGroup({
    required this.label,
    required this.ids,
    required this.icon,
  });

  final String label;
  final List<String> ids;
  final IconData icon;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      mainAxisSize: MainAxisSize.min,
      children: [
        Text(
          label,
          style: UiType.textStyle(
            11.5,
            weight: FontWeight.w600,
            color: c.textMuted,
          ),
        ),
        const SizedBox(height: 4),
        Wrap(
          spacing: 6,
          runSpacing: 4,
          children: [
            for (final id in ids)
              Container(
                padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 2),
                decoration: BoxDecoration(
                  color: c.surfaceCard,
                  borderRadius: BorderRadius.circular(UiRadius.xs),
                  border: Border.all(color: c.borderHairline),
                ),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Icon(icon, size: 10.5, color: c.textMuted),
                    const SizedBox(width: 4),
                    ConstrainedBox(
                      constraints: const BoxConstraints(maxWidth: 260),
                      child: Text(
                        id,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.tabularStyle(11.5, color: c.textStrong),
                      ),
                    ),
                  ],
                ),
              ),
          ],
        ),
      ],
    );
  }
}

class UiThreadHeader extends StatelessWidget {
  const UiThreadHeader({
    super.key,
    required this.title,
    required this.leading,
    this.status,
    this.statusIcon,
    this.actions = const [],
  });

  final String title;
  final Widget leading;
  final String? status;
  final IconData? statusIcon;
  final List<Widget> actions;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final status = this.status?.trim();
    return Container(
      height: 52,
      padding: const EdgeInsets.symmetric(horizontal: 14),
      decoration: BoxDecoration(
        border: Border(bottom: BorderSide(color: c.borderHairline)),
      ),
      child: Row(
        children: [
          leading,
          const SizedBox(width: 10),
          Expanded(
            child: Row(
              children: [
                Flexible(
                  child: Text(
                    title,
                    key: const ValueKey('thread-header-title'),
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      15,
                      weight: FontWeight.w600,
                      color: c.textStrong,
                    ),
                  ),
                ),
                if (status != null && status.isNotEmpty) ...[
                  const SizedBox(width: 8),
                  if (statusIcon != null) ...[
                    Icon(statusIcon, size: 13, color: c.textMuted),
                    const SizedBox(width: 4),
                  ],
                  Flexible(
                    child: Text(
                      status,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(12.5, color: c.textMuted),
                    ),
                  ),
                ],
              ],
            ),
          ),
          ...actions,
        ],
      ),
    );
  }
}

(IconData, Color) uiStatusLook(UiNodeTone tone, UiColors c) => switch (tone) {
  UiNodeTone.done => (LucideIcons.circleCheck, c.done),
  UiNodeTone.working => (LucideIcons.loaderCircle, c.working),
  UiNodeTone.error => (LucideIcons.circleAlert, c.error),
  UiNodeTone.accent => (LucideIcons.hand, c.accent),
  UiNodeTone.neutral => (LucideIcons.circleDashed, c.textMuted),
};

class UiStatusWord extends StatelessWidget {
  const UiStatusWord({
    super.key,
    required this.tone,
    required this.label,
    this.size = 12.5,
  });

  final UiNodeTone tone;
  final String label;
  final double size;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final (icon, color) = uiStatusLook(tone, c);
    return Semantics(
      label: label,
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          if (tone == UiNodeTone.working)
            WorkingSpinner(size: size, color: color)
          else
            Icon(icon, size: size + 0.5, color: color),
          const SizedBox(width: 6),
          Flexible(
            child: Text(
              label,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(
                size,
                weight: FontWeight.w500,
                color: color,
              ),
            ),
          ),
        ],
      ),
    );
  }
}

class UiAssistantMarkdown extends StatelessWidget {
  const UiAssistantMarkdown(this.text, {super.key});

  final String text;

  @override
  Widget build(BuildContext context) {
    return UiMarkdown(text, style: UiAssistantMessage.textStyleOf(context));
  }
}

class UiPeerMessageBubble extends StatelessWidget {
  const UiPeerMessageBubble({
    super.key,
    required this.senderName,
    this.senderAvatarUrl,
    this.body,
    this.below = const [],
    this.avatarKey,
    this.speakerKey,
    this.bubbleKey,
    this.bubbleWrapper,
  });

  final String senderName;
  final String? senderAvatarUrl;
  final Widget? body;
  final List<Widget> below;
  final Key? avatarKey;
  final Key? speakerKey;
  final Key? bubbleKey;
  final Widget Function(Widget bubble)? bubbleWrapper;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    Widget? bubble;
    if (body != null) {
      bubble = Container(
        key: bubbleKey,
        padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
        decoration: BoxDecoration(
          color: c.surfaceCard,
          border: Border.all(color: c.borderHairline),
          borderRadius: BorderRadius.only(
            topLeft: Radius.circular(tokens.bubble),
            topRight: Radius.circular(tokens.bubble),
            bottomRight: Radius.circular(tokens.bubble),
            bottomLeft: const Radius.circular(6),
          ),
        ),
        child: DefaultTextStyle.merge(
          style: UiType.textStyle(14, color: c.textStrong, height: 1.48),
          child: body!,
        ),
      );
      if (bubbleWrapper != null) {
        bubble = bubbleWrapper!(bubble);
      }
    }

    return LayoutBuilder(
      builder: (context, box) => ConstrainedBox(
        constraints: BoxConstraints(
          maxWidth: box.maxWidth.isFinite ? box.maxWidth * 0.78 : 560,
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Padding(
              padding: const EdgeInsets.only(top: 18, right: 10),
              child: UiAvatar(
                key: avatarKey,
                name: senderName,
                imageUrl: senderAvatarUrl,
                size: 28,
              ),
            ),
            Flexible(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  if (senderName.isNotEmpty)
                    Padding(
                      padding: const EdgeInsets.only(left: 2, bottom: 4),
                      child: Text(
                        senderName,
                        key: speakerKey,
                        style: UiType.textStyle(
                          12,
                          weight: FontWeight.w600,
                          color: c.textMuted,
                        ),
                      ),
                    ),
                  ?bubble,
                  if (below.isNotEmpty) ...[
                    if (bubble != null) const SizedBox(height: 8),
                    for (var i = 0; i < below.length; i++) ...[
                      if (i > 0) const SizedBox(height: 8),
                      below[i],
                    ],
                  ],
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }
}
