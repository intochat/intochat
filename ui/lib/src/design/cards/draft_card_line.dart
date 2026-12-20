part of 'draft_card.dart';

class _Line extends StatefulWidget {
  const _Line({
    required this.value,
    required this.readOnly,
    required this.onChanged,
    this.label,
    this.multiline = false,
    this.strong = false,
    this.last = false,
  });

  final String? label;
  final String value;
  final bool readOnly;
  final bool multiline;
  final bool strong;
  final bool last;
  final ValueChanged<String> onChanged;

  @override
  State<_Line> createState() => _LineState();
}

class _LineState extends State<_Line> {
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
    if (widget.readOnly) return;
    _byKey = byKey;
    _text.text = widget.value;
    setState(() => _editing = true);
    WidgetsBinding.instance.addPostFrameCallback((_) => _focus.requestFocus());
  }

  void _commit({bool back = true}) {
    final v = _text.text.trimRight();
    if (v.trim().isNotEmpty && v != widget.value) widget.onChanged(v);
    setState(() => _editing = false);
    if (back) _back();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final style = UiType.textStyle(
      widget.multiline ? 14 : 13.5,
      weight: widget.strong ? FontWeight.w600 : FontWeight.w400,
      color: c.textStrong,
      height: widget.multiline ? 1.55 : 1.35,
    );
    final Widget value = _editing
        ? Focus(
            onKeyEvent: (_, e) {
              if (e is! KeyDownEvent) return KeyEventResult.ignored;
              if (e.logicalKey == LogicalKeyboardKey.escape) {
                setState(() => _editing = false);
                _back();
                return KeyEventResult.handled;
              }
              final kb = HardwareKeyboard.instance;
              if (e.logicalKey == LogicalKeyboardKey.enter &&
                  (kb.isMetaPressed || kb.isControlPressed)) {
                _commit();
                return KeyEventResult.handled;
              }
              return KeyEventResult.ignored;
            },
            child: UiMixField(
              label: '',
              controller: _text,
              focusNode: _focus,
              multiline: widget.multiline,
              onSubmitted: widget.multiline ? null : (_) => _commit(),
            ),
          )
        : Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Expanded(child: Text(widget.value, style: style)),
              if (!widget.readOnly) ...[
                const SizedBox(width: 8),
                Padding(
                  padding: const EdgeInsets.only(top: 2),
                  child: Icon(
                    LucideIcons.pencil,
                    size: 13,
                    color: _hover ? c.textBody : c.textSubtle,
                  ),
                ),
              ],
            ],
          );
    return Stop(
      onActivate: widget.readOnly || _editing
          ? null
          : () => _start(byKey: true),
      builder: (context, v) => MouseRegion(
        cursor: widget.readOnly || _editing
            ? MouseCursor.defer
            : SystemMouseCursors.text,
        onEnter: (_) => setState(() => _hover = true),
        onExit: (_) => setState(() => _hover = false),
        child: GestureDetector(
          behavior: HitTestBehavior.opaque,
          onTap: _editing ? null : _start,
          child: AnimatedContainer(
            duration: UiTokens.of(context).fast,
            padding: EdgeInsets.symmetric(
              horizontal: 12,
              vertical: widget.multiline ? 12 : 9,
            ),
            decoration: BoxDecoration(
              color: v.selected
                  ? c.accentTint
                  : (_hover && !widget.readOnly && !_editing
                        ? c.surfaceSunk
                        : UiColors.transparent),
              border: widget.last
                  ? null
                  : Border(bottom: BorderSide(color: c.borderHairline)),
            ),
            child: widget.label == null
                ? value
                : Row(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      SizedBox(
                        width: 64,
                        child: Padding(
                          padding: EdgeInsets.only(top: _editing ? 7 : 1),
                          child: Text(
                            widget.label!,
                            style: UiType.textStyle(
                              12.5,
                              weight: FontWeight.w600,
                              color: c.textMuted,
                            ),
                          ),
                        ),
                      ),
                      Expanded(child: value),
                    ],
                  ),
          ),
        ),
      ),
    );
  }
}
