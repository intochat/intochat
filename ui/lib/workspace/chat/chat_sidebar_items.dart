part of 'chat_sidebar.dart';

class _FavouriteTile extends StatefulWidget {
  const _FavouriteTile({
    required this.thread,
    required this.selected,
    required this.onTap,
  });

  final ChatShelfThreadDto thread;
  final bool selected;
  final VoidCallback onTap;

  @override
  State<_FavouriteTile> createState() => _FavouriteTileState();
}

class _FavouriteTileState extends State<_FavouriteTile> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final t = UiTokens.of(context);
    final thread = widget.thread;
    final selected = widget.selected;
    final hasAttention = thread.unreadCount > 0;

    return Tooltip(
      message: thread.title,
      child: MouseRegion(
        cursor: SystemMouseCursors.click,
        onEnter: (_) => setState(() => _hover = true),
        onExit: (_) => setState(() => _hover = false),
        child: GestureDetector(
          behavior: HitTestBehavior.opaque,
          onTap: widget.onTap,
          child: AnimatedContainer(
            duration: UiMotion.effectiveDuration(context, t.fast),
            height: 44,
            padding: const EdgeInsets.symmetric(horizontal: 4),
            decoration: BoxDecoration(
              color: selected || _hover ? c.surfaceCard : c.surfacePage,
              borderRadius: BorderRadius.circular(UiRadius.button),
              border: Border.all(
                color: selected ? c.accent : c.borderHairline,
                width: selected ? 1.5 : 1,
              ),
              boxShadow: selected ? UiShadows.sm(c) : null,
            ),
            child: Stack(
              alignment: Alignment.center,
              children: [
                Column(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    if (thread.isMain)
                      const UiInoTile(size: 20)
                    else
                      UiAvatar(
                        name: thread.title,
                        imageUrl: thread.avatarUrl,
                        size: 20,
                      ),
                    const SizedBox(height: 2),
                    Text(
                      thread.title,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      textAlign: TextAlign.center,
                      style: UiType.textStyle(
                        11.5,
                        weight: selected ? FontWeight.w600 : FontWeight.w500,
                        color: selected ? c.accent : c.textMuted,
                      ),
                    ),
                  ],
                ),
                if (thread.working)
                  Positioned(
                    top: 3,
                    right: 3,
                    child: WorkingSpinner(size: 11, color: c.working),
                  )
                else if (hasAttention)
                  Positioned(
                    top: 3,
                    right: 3,
                    child: Icon(LucideIcons.hand, size: 11, color: c.accent),
                  ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

class _EmptyFavouritesSlot extends StatelessWidget {
  const _EmptyFavouritesSlot();

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.fromLTRB(4, 4, 4, 6),
      child: Container(
        height: 44,
        padding: const EdgeInsets.symmetric(horizontal: 10),
        alignment: Alignment.center,
        decoration: BoxDecoration(
          borderRadius: BorderRadius.circular(UiRadius.button),
          border: Border.all(color: c.borderInput),
        ),
        child: Text(
          'Pin or star a chat to keep it on top',
          maxLines: 1,
          overflow: TextOverflow.ellipsis,
          textAlign: TextAlign.center,
          style: UiType.textStyle(12, color: c.textSubtle),
        ),
      ),
    );
  }
}

class _InlineRenameRow extends StatefulWidget {
  const _InlineRenameRow({
    required this.initialTitle,
    required this.onCommit,
    required this.onCancel,
  });

  final String initialTitle;
  final ValueChanged<String> onCommit;
  final VoidCallback onCancel;

  @override
  State<_InlineRenameRow> createState() => _InlineRenameRowState();
}

class _InlineRenameRowState extends State<_InlineRenameRow> {
  late final TextEditingController _ctrl = TextEditingController(
    text: widget.initialTitle,
  );
  final FocusNode _focus = FocusNode();
  bool _done = false;

  @override
  void initState() {
    super.initState();
    _ctrl.selection = TextSelection(
      baseOffset: 0,
      extentOffset: _ctrl.text.length,
    );
    _focus.addListener(() {
      if (!_focus.hasFocus && !_done) {
        _commit();
      }
    });
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted) _focus.requestFocus();
    });
  }

  void _commit() {
    if (_done) return;
    _done = true;
    final trimmed = _ctrl.text.trim();
    if (trimmed.isEmpty || trimmed == widget.initialTitle) {
      widget.onCancel();
    } else {
      widget.onCommit(trimmed);
    }
  }

  @override
  void dispose() {
    _ctrl.dispose();
    _focus.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      height: 34,
      margin: const EdgeInsets.symmetric(vertical: 1),
      padding: const EdgeInsets.symmetric(horizontal: 8),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(UiRadius.sm),
        border: Border.all(color: c.accent, width: 1.5),
        boxShadow: [BoxShadow(color: c.ring, spreadRadius: 2)],
      ),
      alignment: Alignment.centerLeft,
      child: Focus(
        onKeyEvent: (_, event) {
          if (event is KeyDownEvent &&
              event.logicalKey == LogicalKeyboardKey.escape) {
            _done = true;
            widget.onCancel();
            return KeyEventResult.handled;
          }
          return KeyEventResult.ignored;
        },
        child: TextField(
          key: const ValueKey('sidebar-inline-rename-field'),
          controller: _ctrl,
          focusNode: _focus,
          style: UiType.textStyle(
            13,
            weight: FontWeight.w600,
            color: c.textStrong,
          ),
          decoration: const InputDecoration(
            isDense: true,
            filled: false,
            border: InputBorder.none,
            enabledBorder: InputBorder.none,
            focusedBorder: InputBorder.none,
            contentPadding: EdgeInsets.zero,
          ),
          onSubmitted: (_) => _commit(),
        ),
      ),
    );
  }
}

class _HoverSessionRow extends StatefulWidget {
  const _HoverSessionRow({
    required this.child,
    this.onDoubleTap,
    this.hoverTrailing,
  });

  final Widget child;
  final VoidCallback? onDoubleTap;
  final Widget? hoverTrailing;

  @override
  State<_HoverSessionRow> createState() => _HoverSessionRowState();
}

class _HoverSessionRowState extends State<_HoverSessionRow> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    return MouseRegion(
      onEnter: (_) => setState(() => _hover = true),
      onExit: (_) => setState(() => _hover = false),
      child: GestureDetector(
        onDoubleTap: widget.onDoubleTap,
        child: Stack(
          alignment: Alignment.centerRight,
          children: [
            widget.child,
            if (_hover && widget.hoverTrailing != null)
              Positioned(right: 6, child: widget.hoverTrailing!),
          ],
        ),
      ),
    );
  }
}

class _SidebarLinkAction extends StatelessWidget {
  const _SidebarLinkAction({
    super.key,
    required this.label,
    required this.onTap,
  });

  final String label;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(UiRadius.xs),
      child: Padding(
        padding: const EdgeInsets.symmetric(horizontal: 4, vertical: 2),
        child: Text(
          label,
          style: UiType.textStyle(
            12,
            weight: FontWeight.w500,
            color: c.textMuted,
          ),
        ),
      ),
    );
  }
}

class _MenuRow extends StatelessWidget {
  const _MenuRow({required this.icon, required this.label});

  final IconData icon;
  final String label;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        Icon(icon, size: 15, color: c.textMuted),
        const SizedBox(width: 10),
        Text(label, style: UiType.textStyle(13, color: c.textStrong)),
      ],
    );
  }
}
