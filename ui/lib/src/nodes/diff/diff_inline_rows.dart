part of 'diff_view.dart';

class _DiagnosticPillRow extends StatelessWidget {
  const _DiagnosticPillRow({required this.diagnostic});

  final DiffDiagnosticEntry diagnostic;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final (tone, bg, fg) = switch (diagnostic.severity) {
      DiffDiagnosticSeverity.error => (TagTone.error, c.errorBg, c.error),
      DiffDiagnosticSeverity.warning => (
        TagTone.working,
        c.workingBg,
        c.working,
      ),
      DiffDiagnosticSeverity.info => (TagTone.accent, c.accentTint, c.accent),
    };
    return Container(
      margin: const EdgeInsets.symmetric(horizontal: 12, vertical: 3),
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(6),
        border: Border.all(color: fg.withValues(alpha: 0.35)),
      ),
      child: Row(
        children: [
          TagPill(label: diagnostic.code, tone: tone),
          const SizedBox(width: 8),
          Expanded(
            child: Text(
              diagnostic.message,
              style: UiType.textStyle(12, color: fg),
            ),
          ),
        ],
      ),
    );
  }
}

class _InlineCommentRow extends StatelessWidget {
  const _InlineCommentRow({required this.comment});

  final DiffCommentEntry comment;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      margin: const EdgeInsets.symmetric(horizontal: 12, vertical: 3),
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
      decoration: BoxDecoration(
        color: c.surfaceElevated,
        borderRadius: BorderRadius.circular(6),
        border: Border.all(color: c.borderHairline),
      ),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Icon(LucideIcons.messageSquare, size: 13, color: c.accent),
          const SizedBox(width: 6),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              mainAxisSize: MainAxisSize.min,
              children: [
                Text(
                  '${comment.author} · line ${comment.lineNumber}',
                  style: UiType.textStyle(
                    11.5,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
                const SizedBox(height: 2),
                Text(
                  comment.body,
                  style: UiType.textStyle(12, color: c.textBody),
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }
}

class _InlineCommentComposer extends StatelessWidget {
  const _InlineCommentComposer({
    required this.lineNumber,
    required this.controller,
    required this.onSubmit,
  });

  final int lineNumber;
  final TextEditingController controller;
  final VoidCallback onSubmit;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      margin: const EdgeInsets.symmetric(horizontal: 12, vertical: 4),
      padding: const EdgeInsets.all(8),
      decoration: BoxDecoration(
        color: c.surfaceElevated,
        borderRadius: BorderRadius.circular(8),
        border: Border.all(color: c.accentBorder),
      ),
      child: Row(
        children: [
          Expanded(
            child: TextField(
              controller: controller,
              decoration: InputDecoration(
                isDense: true,
                hintText: 'Add review comment on line $lineNumber...',
                border: InputBorder.none,
              ),
              style: UiType.textStyle(12, color: c.textStrong),
              onSubmitted: (_) => onSubmit(),
            ),
          ),
          const SizedBox(width: 8),
          InkWell(
            onTap: onSubmit,
            borderRadius: BorderRadius.circular(6),
            child: Container(
              padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
              decoration: BoxDecoration(
                color: c.accent,
                borderRadius: BorderRadius.circular(6),
              ),
              child: Text(
                'Comment',
                style: UiType.textStyle(
                  11.5,
                  weight: FontWeight.w600,
                  color: c.onAccent,
                ),
              ),
            ),
          ),
        ],
      ),
    );
  }
}
