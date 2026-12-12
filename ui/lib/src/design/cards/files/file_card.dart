import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../../primitives/primitives.dart';
import '../../../theme/colors/ui_colors.dart';
import '../../../theme/mix/ui_theme.dart';
import '../../../theme/tokens/ui_shadows.dart';
import '../../../theme/tokens/ui_tokens.dart';
import '../../keys.dart';
import '../card_shell.dart';

/// A file as cards show it: name, path, icon, size.
class FileRef {
  const FileRef({
    required this.name,
    required this.path,
    required this.icon,
    this.size = '',
    this.where = '',
  });

  final String name;

  /// Full path, e.g. "IntoChat storage / 30 Projects / Acme Corp / CONTEXT.md".
  final String path;
  final IconData icon;
  final String size;

  /// The folder it sits in, short: "30 Projects › Acme Corp".
  final String where;
}

/// File reference chip: in Ino's input and in messages. Click opens the file
/// selected and flashed in Files. Hover shows the path.
class FileChip extends StatefulWidget {
  const FileChip({
    super.key,
    required this.file,
    this.onTap,
    this.onRemove,
    this.missing = false,
  });

  final FileRef file;
  final VoidCallback? onTap;

  /// Input only: the x that takes the file off the message.
  final VoidCallback? onRemove;

  /// The file went to Trash or away since it was attached.
  final bool missing;

  @override
  State<FileChip> createState() => _FileChipState();
}

class _FileChipState extends State<FileChip> {
  final _portal = OverlayPortalController();
  final _link = LayerLink();
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final f = widget.file;
    final fg = widget.missing ? c.textMuted : c.textStrong;
    final hasOverlay = Overlay.maybeOf(context) != null;

    final chipBody = Stop(
      onActivate: widget.onTap,
      builder: (context, v) => GestureDetector(
        onTap: widget.onTap,
        child: SelectionRing(
          on: v.selected,
          radius: tokens.sm,
          child: AnimatedContainer(
            duration: tokens.fast,
            height: 28,
            padding: EdgeInsets.only(
              left: 8,
              right: widget.onRemove == null ? 10 : 4,
            ),
            decoration: BoxDecoration(
              color: _hover && widget.onTap != null
                  ? c.accentTint
                  : c.surfaceCard,
              borderRadius: BorderRadius.circular(tokens.sm),
              border: Border.all(
                color: _hover && widget.onTap != null
                    ? c.accent
                    : c.borderInput,
              ),
            ),
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                Icon(
                  f.icon,
                  size: 14,
                  color: widget.missing ? c.textMuted : c.accent,
                ),
                const SizedBox(width: 6),
                ConstrainedBox(
                  constraints: const BoxConstraints(maxWidth: 260),
                  child: Text(
                    f.name,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style:
                        UiType.textStyle(
                          12.5,
                          weight: FontWeight.w600,
                          color: fg,
                        ).copyWith(
                          decoration: widget.missing
                              ? TextDecoration.lineThrough
                              : null,
                          decorationColor: c.textMuted,
                        ),
                  ),
                ),
                if (widget.onRemove != null) ...[
                  const SizedBox(width: 2),
                  Stop(
                    onActivate: widget.onRemove,
                    builder: (context, v) => GestureDetector(
                      onTap: widget.onRemove,
                      child: MouseRegion(
                        cursor: SystemMouseCursors.click,
                        child: Container(
                          padding: const EdgeInsets.all(4),
                          decoration: BoxDecoration(
                            color: v.selected ? c.accent : null,
                            borderRadius: BorderRadius.circular(tokens.xs),
                          ),
                          child: Icon(
                            LucideIcons.x,
                            size: 13,
                            color: v.selected ? c.onAccent : c.textMuted,
                          ),
                        ),
                      ),
                    ),
                  ),
                ],
              ],
            ),
          ),
        ),
      ),
    );

    return MouseRegion(
      cursor: widget.onTap == null
          ? MouseCursor.defer
          : SystemMouseCursors.click,
      onEnter: (_) {
        setState(() => _hover = true);
        if (hasOverlay) {
          Future.delayed(const Duration(milliseconds: 380), () {
            if (mounted && _hover && !_portal.isShowing) _portal.show();
          });
        }
      },
      onExit: (_) {
        setState(() => _hover = false);
        if (_portal.isShowing) _portal.hide();
      },
      child: hasOverlay
          ? CompositedTransformTarget(
              link: _link,
              child: OverlayPortal(
                controller: _portal,
                overlayChildBuilder: (_) => CompositedTransformFollower(
                  link: _link,
                  targetAnchor: Alignment.topLeft,
                  followerAnchor: Alignment.bottomLeft,
                  offset: const Offset(0, -6),
                  child: Align(
                    alignment: Alignment.bottomLeft,
                    widthFactor: 1,
                    heightFactor: 1,
                    child: IgnorePointer(
                      child: Container(
                        constraints: const BoxConstraints(maxWidth: 420),
                        padding: const EdgeInsets.symmetric(
                          horizontal: 8,
                          vertical: 5,
                        ),
                        decoration: BoxDecoration(
                          color: c.isDark ? c.surfaceCard : c.surfaceInk,
                          borderRadius: BorderRadius.circular(tokens.xs),
                          border: c.isDark
                              ? Border.all(color: c.borderHairline)
                              : null,
                          boxShadow: UiShadows.sm(c),
                        ),
                        child: Text(
                          widget.missing ? '${f.path}  ·  in Trash' : f.path,
                          style: UiType.textStyle(
                            12,
                            weight: FontWeight.w500,
                            color: c.isDark ? c.textStrong : c.onInk,
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
                child: chipBody,
              ),
            )
          : chipBody,
    );
  }
}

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

  /// "Saved", "Updated", "Merged": what Ino did, in the saved line.
  final String verb;

  /// One plain line under the file, e.g. "14 rows, the new close dates".
  final String? note;

  /// Conflict: the two versions side by side, each with where it came from.
  final List<(FileRef, String)> versions;
  final String errorText;
}

/// File card: a file Ino created or changed. Every write shows as one, so the
/// person always sees what changed.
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

  /// "Save to…": another folder.
  final VoidCallback? onSaveTo;
  final VoidCallback? onRetry;

  // Conflict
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

