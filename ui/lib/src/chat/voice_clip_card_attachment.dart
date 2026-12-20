part of 'voice_clip_card.dart';

class AttachmentPreviewCard extends StatefulWidget {
  const AttachmentPreviewCard({
    super.key,
    required this.attachment,
    required this.ctx,
  });

  final AttachmentNode attachment;
  final NodeContext ctx;

  @override
  State<AttachmentPreviewCard> createState() => _AttachmentPreviewCardState();
}

class _AttachmentPreviewCardState extends State<AttachmentPreviewCard> {
  Future<Uint8List>? _imageFuture;

  @override
  void initState() {
    super.initState();
    _maybeStartImageFetch();
  }

  @override
  void didUpdateWidget(covariant AttachmentPreviewCard oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.attachment.url != widget.attachment.url) {
      _imageFuture = null;
      _maybeStartImageFetch();
    }
  }

  void _maybeStartImageFetch() {
    if (parseAttachmentKind(widget.attachment.kind) ==
            WireAttachmentKind.image &&
        widget.ctx.fetchAttachment != null) {
      _imageFuture = widget.ctx.fetchAttachment!(widget.attachment.url);
    }
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final t = UiTokens.of(context);
    final isImage =
        parseAttachmentKind(widget.attachment.kind) == WireAttachmentKind.image;
    final sizeLabel = _formatBytes(widget.attachment.sizeBytes);

    return Container(
      key: ValueKey('attachment-card:${widget.attachment.id}'),
      constraints: const BoxConstraints(maxWidth: 320),
      padding: const EdgeInsets.all(10),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(t.card),
        border: Border.all(color: c.borderHairline),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          if (isImage && _imageFuture != null) ...[
            ClipRRect(
              borderRadius: BorderRadius.circular(t.sm),
              child: FutureBuilder<Uint8List>(
                future: _imageFuture,
                builder: (context, snap) {
                  if (snap.hasData && snap.data!.isNotEmpty) {
                    return Image.memory(
                      snap.data!,
                      height: 150,
                      width: double.infinity,
                      fit: BoxFit.cover,
                      errorBuilder: (_, _, _) => _imagePlaceholder(c),
                    );
                  }
                  return _imagePlaceholder(c);
                },
              ),
            ),
            const SizedBox(height: 8),
          ],
          Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(
                isImage ? LucideIcons.image : LucideIcons.fileText,
                size: 16,
                color: c.accent,
              ),
              const SizedBox(width: 8),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      widget.attachment.fileName,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(
                        13,
                        weight: FontWeight.w600,
                        color: c.textStrong,
                      ),
                    ),
                    Text(
                      '${widget.attachment.mediaType} Â· $sizeLabel',
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(11.5, color: c.textMuted),
                    ),
                  ],
                ),
              ),
            ],
          ),
        ],
      ),
    );
  }

  Widget _imagePlaceholder(UiColors c) => Container(
    height: 96,
    width: double.infinity,
    color: c.surfaceSunk,
    child: Center(
      child: Icon(LucideIcons.image, size: 24, color: c.textSubtle),
    ),
  );
}

String _formatDuration(int? durationMs) {
  if (durationMs == null || durationMs <= 0) return '0:00';
  final totalSeconds = (durationMs / 1000).round();
  final minutes = totalSeconds ~/ 60;
  final seconds = totalSeconds % 60;
  return '$minutes:${seconds.toString().padLeft(2, '0')}';
}

String _formatBytes(int bytes) {
  if (bytes < 1024) return '$bytes B';
  if (bytes < 1024 * 1024) return '${(bytes / 1024).toStringAsFixed(1)} KB';
  return '${(bytes / (1024 * 1024)).toStringAsFixed(1)} MB';
}
