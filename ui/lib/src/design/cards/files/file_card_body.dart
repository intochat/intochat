part of 'file_card.dart';

enum FileCardState { writing, saved, failed, conflict }

class FileCardData {
  const FileCardData({
    required this.file,
    this.verb = 'Saved',
    this.note,
    this.versions = const [],
    this.errorText = 'Couldn\'t save it. Google Drive didn\'t answer. Nothing was lost; I still have the file.',
  });

  final FileRef file;

  final String verb;

  final String? note;

  final List<(FileRef, String)> versions;
  final String errorText;
}

class FileCard extends StatelessWidget {
  const FileCard({
    super.key,
    required this.source,
    required this.data,
    required this.state,
    this.onOpen,
    this.onReveal,
    this.onSaveTo,
    this.onRetry,
    this.onMerge,
    this.onKeep,
  });

  final CardSource source;
  final FileCardData data;
  final FileCardState state;
  final VoidCallback? onOpen;
  final VoidCallback? onReveal;

  final VoidCallback? onSaveTo;
  final VoidCallback? onRetry;

  final VoidCallback? onMerge;
  final ValueChanged<int>? onKeep;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final f = data.file;
    Widget fileRow(FileRef f, {String? line, bool dim = false}) => Row(
      children: [
        Container(
          width: 40,
          height: 40,
          alignment: Alignment.center,
          decoration: BoxDecoration(
            color: c.surfaceSunk,
            borderRadius: BorderRadius.circular(tokens.sm),
            border: Border.all(color: c.borderHairline),
          ),
          child: Icon(f.icon, size: 19, color: dim ? c.textMuted : c.accent),
        ),
        const SizedBox(width: 12),
        Expanded(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(
                f.name,
                maxLines: 2,
                overflow: TextOverflow.ellipsis,
                style: UiType.textStyle(
                  14,
                  weight: FontWeight.w600,
                  color: c.textStrong,
                ),
              ),
              const SizedBox(height: 2),
              Text(
                line ?? [if (f.size.isNotEmpty) f.size, f.where].join(' · '),
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: UiType.textStyle(12.5, color: c.textMuted, tnum: true),
              ),
            ],
          ),
        ),
      ],
    );

    final status = switch (state) {
      FileCardState.writing => CardChip(
        label: 'Writing',
        fg: c.textBody,
        bg: c.surfaceSunk,
        icon: WorkingSpinner(size: 11, color: c.textBody),
      ),
      FileCardState.saved => CardChip(
        label: data.verb,
        fg: c.done,
        bg: c.doneBg,
        icon: Icon(LucideIcons.check, size: 12, color: c.done),
      ),
      FileCardState.failed => CardChip(
        label: 'Not saved',
        fg: c.error,
        bg: c.errorBg,
        icon: Icon(LucideIcons.triangleAlert, size: 12, color: c.error),
      ),
      FileCardState.conflict => CardChip(
        label: 'Two versions',
        fg: c.textStrong,
        bg: c.accentTint,
        icon: Icon(LucideIcons.hand, size: 12, color: c.accent),
      ),
    };

    return CardShell(
      source: source,
      status: status,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        mainAxisSize: MainAxisSize.min,
        children: [
          if (state == FileCardState.conflict) ...[
            Text(
              'Two machines changed the same file. I can merge them, or you keep one.',
              style: UiType.textStyle(13.5, color: c.textBody, height: 1.45),
            ),
            const SizedBox(height: 12),
            for (var i = 0; i < data.versions.length; i++) ...[
              Container(
                padding: const EdgeInsets.all(10),
                decoration: BoxDecoration(
                  borderRadius: BorderRadius.circular(tokens.button),
                  border: Border.all(color: c.borderHairline),
                ),
                child: Row(
                  children: [
                    Container(
                      width: 22,
                      height: 22,
                      alignment: Alignment.center,
                      decoration: BoxDecoration(
                        color: c.surfaceSunk,
                        borderRadius: BorderRadius.circular(tokens.xs),
                      ),
                      child: Text(
                        'V${i + 1}',
                        style: UiType.textStyle(
                          11.5,
                          weight: FontWeight.w700,
                          color: c.textBody,
                          tnum: true,
                        ),
                      ),
                    ),
                    const SizedBox(width: 10),
                    Expanded(
                      child: fileRow(
                        data.versions[i].$1,
                        line: data.versions[i].$2,
                      ),
                    ),
                  ],
                ),
              ),
              const SizedBox(height: 8),
            ],
            const SizedBox(height: 4),
            PromptOptions(
              options: [
                PromptOption(
                  'Merge them',
                  icon: LucideIcons.gitMerge,
                  onTap: onMerge,
                ),
                for (var i = 0; i < data.versions.length; i++)
                  PromptOption(
                    'Keep V${i + 1}',
                    detail: data.versions[i].$2,
                    onTap: onKeep == null ? null : () => onKeep!(i),
                  ),
                PromptOption(
                  'Show in Files',
                  icon: LucideIcons.folderSearch,
                  onTap: onReveal,
                ),
              ],
            ),
          ] else ...[
            fileRow(
              f,
              line: state == FileCardState.writing
                  ? 'Saving to ${f.where}'
                  : [
                      if (f.size.isNotEmpty) f.size,
                      '${state == FileCardState.saved ? 'In' : 'For'} ${f.where}',
                    ].join(' · '),
              dim: state == FileCardState.writing,
            ),
            if (data.note != null && state != FileCardState.failed) ...[
              const SizedBox(height: 10),
              Text(
                data.note!,
                style: UiType.textStyle(13, color: c.textBody, height: 1.45),
              ),
            ],
            const SizedBox(height: 14),
            switch (state) {
              FileCardState.writing => const Row(
                children: [
                  Skeleton(width: 84, height: 30),
                  SizedBox(width: 8),
                  Skeleton(width: 120, height: 30),
                ],
              ),
              FileCardState.failed => CardError(
                text: data.errorText,
                onRetry: onRetry,
              ),
              _ => Wrap(
                spacing: 8,
                runSpacing: 8,
                children: [
                  UiMixButton.preset(
                    label: 'Open',
                    iconData: LucideIcons.squareArrowOutUpRight,
                    style: UiMixButtonStyle.primary,
                    compact: true,
                    onPressed: onOpen,
                  ),
                  UiMixButton.preset(
                    label: 'Reveal in Files',
                    iconData: LucideIcons.folderSearch,
                    style: UiMixButtonStyle.secondary,
                    compact: true,
                    onPressed: onReveal,
                  ),
                  UiMixButton.preset(
                    label: 'Save to…',
                    iconData: LucideIcons.folderInput,
                    style: UiMixButtonStyle.secondary,
                    compact: true,
                    onPressed: onSaveTo,
                  ),
                ],
              ),
            },
          ],
        ],
      ),
    );
  }
}
