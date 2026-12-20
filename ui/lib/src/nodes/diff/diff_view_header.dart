part of 'diff_view.dart';


class _DiffHeader extends StatelessWidget {
  const _DiffHeader({
    required this.title,
    required this.fileCount,
    required this.totalAdditions,
    required this.totalDeletions,
    required this.reviewRound,
    required this.maxRounds,
    required this.verdict,
    required this.splitMode,
    required this.onToggleSplit,
  });

  final String title;
  final int fileCount;
  final int totalAdditions;
  final int totalDeletions;
  final int reviewRound;
  final int maxRounds;
  final DiffVerdict verdict;
  final bool splitMode;
  final VoidCallback onToggleSplit;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final verdictLabel = switch (verdict) {
      DiffVerdict.passed => 'Passed',
      DiffVerdict.failed => 'Failed',
      DiffVerdict.pending => 'Pending',
    };
    final verdictTone = switch (verdict) {
      DiffVerdict.passed => TagTone.done,
      DiffVerdict.failed => TagTone.error,
      DiffVerdict.pending => TagTone.working,
    };

    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
      decoration: BoxDecoration(
        color: c.surfaceElevated,
        border: Border(bottom: BorderSide(color: c.borderHairline)),
      ),
      child: Wrap(
        spacing: 8,
        runSpacing: 6,
        alignment: WrapAlignment.spaceBetween,
        crossAxisAlignment: WrapCrossAlignment.center,
        children: [
          Wrap(
            spacing: 8,
            runSpacing: 6,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              Icon(LucideIcons.gitPullRequest, size: 15, color: c.accent),
              Text(
                title,
                style: UiType.textStyle(
                  13.5,
                  weight: FontWeight.w600,
                  color: c.textStrong,
                ),
              ),
              TagPill(
                label: 'Review $reviewRound/$maxRounds $verdictLabel',
                tone: verdictTone,
                icon: switch (verdict) {
                  DiffVerdict.passed => LucideIcons.circleCheck,
                  DiffVerdict.failed => LucideIcons.circleAlert,
                  DiffVerdict.pending => LucideIcons.clock,
                },
              ),
              Text(
                '$fileCount file(s)',
                style: UiType.textStyle(12, color: c.textMuted, tnum: true),
              ),
              Text(
                '+$totalAdditions',
                style: UiType.textStyle(
                  12,
                  weight: FontWeight.w600,
                  color: c.done,
                  tnum: true,
                ),
              ),
              Text(
                '-$totalDeletions',
                style: UiType.textStyle(
                  12,
                  weight: FontWeight.w600,
                  color: c.error,
                  tnum: true,
                ),
              ),
            ],
          ),
          InkWell(
            borderRadius: BorderRadius.circular(6),
            onTap: onToggleSplit,
            child: Container(
              padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
              decoration: BoxDecoration(
                color: c.surfaceCard,
                borderRadius: BorderRadius.circular(6),
                border: Border.all(color: c.borderHairline),
              ),
              child: Text(
                splitMode ? 'Split' : 'Unified',
                style: UiType.textStyle(
                  11.5,
                  weight: FontWeight.w500,
                  color: c.textBody,
                ),
              ),
            ),
          ),
        ],
      ),
    );
  }
}

