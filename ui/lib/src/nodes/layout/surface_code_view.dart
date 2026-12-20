part of 'surface_node.dart';

class _CodeSurfaceView extends StatefulWidget {
  const _CodeSurfaceView({
    required this.title,
    required this.language,
    required this.source,
    required this.maxHeight,
  });

  final String title;
  final String language;
  final String source;
  final double maxHeight;

  @override
  State<_CodeSurfaceView> createState() => _CodeSurfaceViewState();
}

class _CodeSurfaceViewState extends State<_CodeSurfaceView> {
  bool _copied = false;

  Future<void> _copy() async {
    await Clipboard.setData(ClipboardData(text: widget.source));
    if (!mounted) return;
    setState(() => _copied = true);
    await Future<void>.delayed(const Duration(seconds: 2));
    if (mounted) setState(() => _copied = false);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final lines = splitSourceLines(widget.source);

    return Container(
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        borderRadius: BorderRadius.circular(tokens.surfaceRadius),
        border: Border.all(color: c.borderHairline),
      ),
      clipBehavior: Clip.antiAlias,
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Container(
            padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
            decoration: BoxDecoration(
              color: c.surfaceElevated,
              border: Border(bottom: BorderSide(color: c.borderHairline)),
            ),
            child: Row(
              children: [
                Icon(LucideIcons.fileCode, size: 14, color: c.accent),
                const SizedBox(width: 6),
                Expanded(
                  child: Text(
                    widget.title,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      12.5,
                      weight: FontWeight.w600,
                      color: c.textStrong,
                    ),
                  ),
                ),
                Container(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 6,
                    vertical: 2,
                  ),
                  decoration: BoxDecoration(
                    color: c.surfaceSunk,
                    borderRadius: BorderRadius.circular(4),
                    border: Border.all(color: c.borderHairline),
                  ),
                  child: Text(
                    widget.language.toUpperCase(),
                    style: UiType.textStyle(
                      12,
                      weight: FontWeight.w600,
                      color: c.muted,
                    ),
                  ),
                ),
                const SizedBox(width: 8),
                InkWell(
                  onTap: _copy,
                  borderRadius: BorderRadius.circular(6),
                  child: Padding(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 6,
                      vertical: 4,
                    ),
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Icon(
                          _copied ? LucideIcons.check : LucideIcons.copy,
                          size: 13,
                          color: _copied ? c.done : c.muted,
                        ),
                        const SizedBox(width: 4),
                        Text(
                          _copied ? 'Copied' : 'Copy',
                          style: UiType.textStyle(
                            11.5,
                            weight: FontWeight.w600,
                            color: _copied ? c.done : c.muted,
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
              ],
            ),
          ),
          ConstrainedBox(
            constraints: BoxConstraints(maxHeight: widget.maxHeight),
            child: SingleChildScrollView(
              primary: false,
              padding: const EdgeInsets.all(12),
              child: SingleChildScrollView(
                primary: false,
                scrollDirection: Axis.horizontal,
                child: SelectableText(
                  [
                    for (var i = 0; i < lines.length; i++)
                      '${'${i + 1}'.padLeft(3)}  ${lines[i]}',
                  ].join('\n'),
                  style: UiType.textStyle(
                    12,
                    color: c.textBody,
                    height: 1.45,
                    tnum: true,
                  ),
                ),
              ),
            ),
          ),
        ],
      ),
    );
  }
}
