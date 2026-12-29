import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_brand_icon.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_markdown.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// User & Assistant chat message component (IntoChat.figcraft Page 08 & 10, DESIGN.md §2.1 & §4.3).
final class IcChatBubble extends StatefulWidget {
  const IcChatBubble({
    super.key,
    required this.role,
    required this.text,
    this.authorName,
    this.brandAsset,
    this.modelLabel,
    this.copyText,
    this.content = const [],
    this.failed = false,
    this.errorText,
    this.attachments = const [],
    this.onRetry,
    this.onEdit,
  });

  final String role;
  final String text;
  final String? authorName;
  final String? brandAsset;
  final String? modelLabel;
  final String? copyText;
  final List<Widget> content;
  final bool failed;
  final String? errorText;
  final List<String> attachments;
  final VoidCallback? onRetry;
  final VoidCallback? onEdit;

  @override
  State<IcChatBubble> createState() => _IcChatBubbleState();
}

final class _IcChatBubbleState extends State<IcChatBubble> {
  bool _copied = false;

  void _copy() {
    final payload = widget.copyText ?? widget.text;
    if (payload.isEmpty) return;
    unawaited(Clipboard.setData(ClipboardData(text: payload)));
    setState(() => _copied = true);
    Future<void>.delayed(const Duration(seconds: 2), () {
      if (mounted) setState(() => _copied = false);
    });
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final isUser = widget.role.toLowerCase() == 'user';

    if (isUser) {
      final (faultBg, faultFg, _) = t.colors.toneColors(IcStatusTone.fault);
      final bubble = Container(
        padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 10),
        decoration: BoxDecoration(
          color: widget.failed ? faultBg : t.colors.bubbleMine,
          borderRadius: BorderRadius.circular(16),
          border: widget.failed ? Border.all(color: faultFg) : null,
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          spacing: t.space.p6,
          children: [
            if (widget.attachments.isNotEmpty)
              Wrap(
                spacing: t.space.p6,
                runSpacing: t.space.p6,
                children: [
                  for (final att in widget.attachments)
                    Container(
                      padding: const EdgeInsets.symmetric(
                        horizontal: 8,
                        vertical: 3,
                      ),
                      decoration: BoxDecoration(
                        color: t.colors.surface,
                        borderRadius: BorderRadius.circular(t.radii.sm),
                        border: Border.all(color: t.colors.border),
                      ),
                      child: Row(
                        mainAxisSize: MainAxisSize.min,
                        spacing: 4,
                        children: [
                          IcIcon(
                            name: 'paperclip',
                            size: 12,
                            color: t.colors.inkMuted,
                          ),
                          Text(att, style: t.type.caption),
                        ],
                      ),
                    ),
                ],
              ),
            if (widget.text.isNotEmpty)
              Text(
                widget.text,
                style: t.type.body.copyWith(
                  color: widget.failed ? t.colors.ink : t.colors.onBubbleMine,
                ),
              ),
          ],
        ),
      );

      return Align(
        alignment: Alignment.centerRight,
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 560),
          child: widget.failed
              ? Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.end,
                  spacing: t.space.p6,
                  children: [
                    bubble,
                    Wrap(
                      alignment: WrapAlignment.end,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      spacing: t.space.p8,
                      runSpacing: t.space.p4,
                      children: [
                        Row(
                          mainAxisSize: MainAxisSize.min,
                          spacing: 4,
                          children: [
                            IcIcon(
                              name: 'alert-circle',
                              size: 13,
                              color: faultFg,
                            ),
                            Text(
                              widget.errorText?.isNotEmpty == true
                                  ? widget.errorText!
                                  : 'Failed to send',
                              style: t.type.caption.copyWith(color: faultFg),
                            ),
                          ],
                        ),
                        if (widget.onRetry != null)
                          IcButton(
                            key: const ValueKey('chat-bubble-retry'),
                            label: 'Retry',
                            icon: 'refresh-cw',
                            tone: IcButtonTone.secondary,
                            size: IcControlSize.sm,
                            onPressed: widget.onRetry,
                          ),
                        if (widget.onEdit != null)
                          IcButton(
                            key: const ValueKey('chat-bubble-edit'),
                            label: 'Edit',
                            icon: 'pencil',
                            tone: IcButtonTone.ghost,
                            size: IcControlSize.sm,
                            onPressed: widget.onEdit,
                          ),
                      ],
                    ),
                  ],
                )
              : bubble,
        ),
      );
    }

    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: t.space.p10,
      children: [
        if ((widget.authorName != null && widget.authorName!.isNotEmpty) ||
            (widget.brandAsset != null && widget.brandAsset!.isNotEmpty))
          Row(
            spacing: t.space.p8,
            children: [
              if (widget.brandAsset != null && widget.brandAsset!.isNotEmpty)
                IcBrandIcon(assetId: widget.brandAsset!, size: 18),
              if (widget.authorName != null && widget.authorName!.isNotEmpty)
                Text(widget.authorName!, style: t.type.bodyStrong),
            ],
          ),
        for (final item in widget.content) item,
        if (widget.text.isNotEmpty) IcMarkdown(text: widget.text),
        if ((widget.copyText != null && widget.copyText!.isNotEmpty) ||
            (widget.modelLabel != null && widget.modelLabel!.isNotEmpty))
          Row(
            spacing: t.space.p12,
            children: [
              if (widget.copyText != null && widget.copyText!.isNotEmpty)
                NakedButton(
                  onPressed: _copy,
                  semanticLabel: 'Copy message',
                  builder: (_, state, _) => Row(
                    mainAxisSize: MainAxisSize.min,
                    spacing: 4,
                    children: [
                      IcIcon(
                        name: _copied ? 'check' : 'copy',
                        size: 13,
                        color: _copied
                            ? t.colors.done
                            : state.isHovered
                            ? t.colors.ink
                            : t.colors.inkMuted,
                      ),
                      Text(
                        _copied ? 'Copied' : 'Copy',
                        style: t.type.caption.copyWith(
                          color: _copied
                              ? t.colors.done
                              : state.isHovered
                              ? t.colors.ink
                              : t.colors.inkMuted,
                        ),
                      ),
                    ],
                  ),
                ),
              if (widget.modelLabel != null && widget.modelLabel!.isNotEmpty)
                Flexible(
                  child: Text(
                    widget.modelLabel!,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.caption.copyWith(color: t.colors.inkMuted),
                  ),
                ),
            ],
          ),
      ],
    );
  }
}
