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
  });

  final String role;
  final String text;
  final String? authorName;
  final String? brandAsset;
  final String? modelLabel;
  final String? copyText;
  final List<Widget> content;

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
      return Align(
        alignment: Alignment.centerRight,
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 560),
          child: Container(
            padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 10),
            decoration: BoxDecoration(
              color: t.colors.bubbleMine,
              borderRadius: BorderRadius.circular(t.radii.cardV81),
            ),
            child: Text(
              widget.text,
              style: t.type.body.copyWith(color: t.colors.onBubbleMine),
            ),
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
