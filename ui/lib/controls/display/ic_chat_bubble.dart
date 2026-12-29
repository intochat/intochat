import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_brand_icon.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_markdown.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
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
    this.sending = false,
    this.errorText,
    this.attachments = const [],
    this.actions = const [],
  });

  final String role;
  final String text;
  final String? authorName;
  final String? brandAsset;
  final String? modelLabel;
  final String? copyText;
  final List<Widget> content;
  final bool failed;
  final bool sending;
  final String? errorText;
  final List<String> attachments;
  final List<Widget> actions;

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
      final hasDetails =
          widget.failed ||
          widget.sending ||
          widget.attachments.isNotEmpty ||
          widget.actions.isNotEmpty ||
          (widget.errorText != null && widget.errorText!.isNotEmpty);

      final bubble = Container(
        padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 10),
        decoration: BoxDecoration(
          color: widget.failed ? t.colors.faultSoft : t.colors.bubbleMine,
          borderRadius: BorderRadius.circular(16),
          border: widget.failed
              ? Border.all(color: t.colors.fault, width: 1.5)
              : null,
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
                        border: Border.all(
                          color: widget.failed
                              ? t.colors.fault
                              : t.colors.border,
                        ),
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
                          Text(
                            att,
                            style: t.type.caption.copyWith(color: t.colors.ink),
                          ),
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

      if (!hasDetails) {
        return Align(
          alignment: Alignment.centerRight,
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 560),
            child: bubble,
          ),
        );
      }

      return Align(
        alignment: Alignment.centerRight,
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 560),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.end,
            spacing: t.space.p6,
            children: [
              bubble,
              if (widget.failed)
                Row(
                  mainAxisSize: MainAxisSize.min,
                  spacing: 6,
                  children: [
                    IcIcon(name: 'warning', size: 13, color: t.colors.fault),
                    Flexible(
                      child: Text(
                        (widget.errorText != null &&
                                widget.errorText!.isNotEmpty)
                            ? 'Failed to send · ${widget.errorText!}'
                            : 'Failed to send',
                        textAlign: TextAlign.right,
                        style: t.type.caption.copyWith(color: t.colors.fault),
                      ),
                    ),
                  ],
                )
              else if (widget.sending)
                Text(
                  'Sending…',
                  style: t.type.caption.copyWith(color: t.colors.inkMuted),
                ),
              if (widget.actions.isNotEmpty)
                Wrap(
                  alignment: WrapAlignment.end,
                  spacing: t.space.p6,
                  runSpacing: t.space.p6,
                  children: widget.actions,
                ),
            ],
          ),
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
