part of 'conversation_patterns.dart';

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
