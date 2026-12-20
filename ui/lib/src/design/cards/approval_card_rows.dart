part of 'approval_card.dart';

class _HeaderRow extends StatelessWidget {
  const _HeaderRow({required this.d});

  final ApprovalData d;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final st = UiType.textStyle(
      12,
      weight: FontWeight.w600,
      color: c.textMuted,
    );
    return Container(
      height: 34,
      padding: const EdgeInsets.symmetric(horizontal: 12),
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        borderRadius: BorderRadius.vertical(
          top: Radius.circular(UiTokens.of(context).button - 1),
        ),
      ),
      child: Row(
        children: [
          Expanded(flex: 5, child: Text(d.labelHeader, style: st)),
          if (d.rows.any((r) => r.amount != null))
            Expanded(
              flex: 2,
              child: Text(
                d.amountHeader,
                style: st,
                textAlign: TextAlign.right,
              ),
            ),
          const SizedBox(width: 16),
          Expanded(flex: 4, child: Text(d.valueLabel, style: st)),
        ],
      ),
    );
  }
}

class _Row extends StatefulWidget {
  const _Row({
    required this.row,
    required this.readOnly,
    required this.onEdited,
  });

  final ApprovalRow row;
  final bool readOnly;
  final VoidCallback onEdited;

  @override
  State<_Row> createState() => _RowState();
}

class _RowState extends State<_Row> {
  bool _editing = false;
  bool _hover = false;

  bool _byKey = false;
  final _text = TextEditingController();
  final _focus = FocusNode();

  @override
  void initState() {
    super.initState();
    _focus.addListener(() {
      if (!_focus.hasFocus && _editing) _commit(back: false);
    });
  }

  @override
  void dispose() {
    _text.dispose();
    _focus.dispose();
    super.dispose();
  }

  void _back() {
    if (_byKey) PromptKeys.maybeOf(context)?.refocus();
    _byKey = false;
  }

  void _start({bool byKey = false}) {
    _byKey = byKey;
    _text.text = widget.row.newValue;
    _text.selection = TextSelection(
      baseOffset: 0,
      extentOffset: _text.text.length,
    );
    setState(() => _editing = true);
    WidgetsBinding.instance.addPostFrameCallback((_) => _focus.requestFocus());
  }

  void _commit({bool back = true}) {
    final v = _text.text.trim();
    if (v.isNotEmpty && v != widget.row.newValue) {
      widget.row.newValue = v;
      widget.row.edited = true;
      widget.onEdited();
    }
    setState(() => _editing = false);
    if (back) _back();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final r = widget.row;
    final valueStyle = UiType.textStyle(
      13,
      weight: FontWeight.w600,
      color: r.edited ? c.accent : c.textStrong,
      tnum: true,
    );
    Widget value;
    if (_editing) {
      value = Focus(
        onKeyEvent: (_, e) {
          if (e is KeyDownEvent && e.logicalKey == LogicalKeyboardKey.escape) {
            setState(() => _editing = false);
            _back();
            return KeyEventResult.handled;
          }
          return KeyEventResult.ignored;
        },
        child: UiMixField(
          label: '',
          controller: _text,
          focusNode: _focus,
          onSubmitted: (_) => _commit(),
        ),
      );
    } else {
      value = Stop(
        onActivate: widget.readOnly ? null : () => _start(byKey: true),
        builder: (context, v) {
          final lit = (_hover || v.selected) && !widget.readOnly;
          return MouseRegion(
            cursor: widget.readOnly
                ? MouseCursor.defer
                : SystemMouseCursors.text,
            onEnter: (_) => setState(() => _hover = true),
            onExit: (_) => setState(() => _hover = false),
            child: GestureDetector(
              onTap: widget.readOnly ? null : _start,
              child: SelectionRing(
                on: v.selected,
                radius: UiTokens.of(context).xs,
                child: Container(
                  height: 26,
                  padding: const EdgeInsets.symmetric(horizontal: 6),
                  decoration: BoxDecoration(
                    color: lit ? c.surfaceSunk : UiColors.transparent,
                    borderRadius: BorderRadius.circular(
                      UiTokens.of(context).xs,
                    ),
                  ),
                  child: Row(
                    children: [
                      Flexible(
                        child: Text(
                          r.newValue,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: valueStyle,
                        ),
                      ),
                      if (lit) ...[
                        const SizedBox(width: 6),
                        Icon(LucideIcons.pencil, size: 12, color: c.textMuted),
                      ],
                    ],
                  ),
                ),
              ),
            ),
          );
        },
      );
    }
    return Container(
      constraints: const BoxConstraints(minHeight: 40),
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 6),
      decoration: BoxDecoration(
        border: Border(top: BorderSide(color: c.borderHairline)),
      ),
      child: Row(
        children: [
          Expanded(
            flex: 5,
            child: Text(
              r.label,
              maxLines: 2,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(
                13,
                weight: FontWeight.w500,
                color: c.textBody,
              ),
            ),
          ),
          if (r.amount != null)
            Expanded(
              flex: 2,
              child: Text(
                r.amount!,
                textAlign: TextAlign.right,
                style: UiType.textStyle(13, color: c.textBody, tnum: true),
              ),
            ),
          const SizedBox(width: 16),
          Expanded(
            flex: 4,
            child: Row(
              children: [
                Text(
                  r.oldValue,
                  style:
                      UiType.textStyle(
                        13,
                        color: r.warn ? c.error : c.textMuted,
                        tnum: true,
                      ).copyWith(
                        decoration: TextDecoration.lineThrough,
                        decorationColor: r.warn ? c.error : c.textMuted,
                      ),
                ),
                Padding(
                  padding: const EdgeInsets.symmetric(horizontal: 4),
                  child: Icon(
                    LucideIcons.arrowRight,
                    size: 12,
                    color: c.textSubtle,
                  ),
                ),
                Expanded(child: value),
              ],
            ),
          ),
        ],
      ),
    );
  }
}
