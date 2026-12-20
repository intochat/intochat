part of 'command_palette.dart';

extension _CommandPaletteView on _CommandPaletteState {
  Widget _buildSurface(
    BuildContext context,
    List<CommandPaletteEntry> entries,
    int safeIndex,
  ) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return UiAcrylicSurface(
      radius: widget.standalone ? 14 : tokens.panel,
      color: c.chrome,
      borderColor: c.chromeBorder,
      padding: EdgeInsets.zero,
      shadows: widget.standalone ? const [] : UiShadows.xl(c),
      child: Column(
        mainAxisSize: widget.standalone ? MainAxisSize.max : MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(18, 14, 18, 12),
            child: Row(
              children: [
                Icon(LucideIcons.search, size: 18, color: c.textMuted),
                const SizedBox(width: 12),
                Expanded(
                  child: TextField(
                    key: const ValueKey('command-palette-input'),
                    controller: _text,
                    focusNode: _focus,
                    style: UiType.textStyle(15, color: c.textStrong),
                    decoration: InputDecoration(
                      isDense: true,
                      border: InputBorder.none,
                      hintText:
                          'Search apps, = calculate, > commands, or ask Ino…',
                      hintStyle: UiType.textStyle(15, color: c.textMuted),
                    ),
                    onSubmitted: (_) {
                      if (entries.isNotEmpty) entries[safeIndex].onRun();
                    },
                  ),
                ),
                const UiKeyCap.flat('Esc'),
              ],
            ),
          ),
          Container(height: 1, color: c.borderHairline),
          Flexible(
            fit: widget.standalone ? FlexFit.tight : FlexFit.loose,
            child: ListView.builder(
              shrinkWrap: !widget.standalone,
              padding: const EdgeInsets.all(8),
              itemCount: entries.length,
              itemBuilder: (context, index) {
                final item = entries[index];
                final showHeader =
                    index == 0 || entries[index - 1].section != item.section;
                final selected = index == safeIndex;
                return Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    if (showHeader)
                      Padding(
                        padding: EdgeInsets.fromLTRB(
                          12,
                          index == 0 ? 2 : 8,
                          12,
                          4,
                        ),
                        child: Text(
                          item.section.toUpperCase(),
                          style: UiType.textStyle(
                            11,
                            weight: FontWeight.w600,
                            color: c.textMuted,
                          ),
                        ),
                      ),
                    GestureDetector(
                      onTap: item.onRun,
                      child: MouseRegion(
                        cursor: SystemMouseCursors.click,
                        onEnter: (_) => _rebuild(() => _selectedIndex = index),
                        child: Container(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 12,
                            vertical: 8,
                          ),
                          decoration: BoxDecoration(
                            color: selected
                                ? c.selectedOverlay
                                : UiColors.transparent,
                            borderRadius: BorderRadius.circular(tokens.button),
                          ),
                          child: Row(
                            children: [
                              if (item.appId != null)
                                IcAppIcon(
                                  appId: item.appId!,
                                  icon: item.icon,
                                  accentHex: item.accentHex,
                                  size: 24,
                                )
                              else
                                Container(
                                  width: 24,
                                  height: 24,
                                  alignment: Alignment.center,
                                  decoration: BoxDecoration(
                                    color: c.surfaceSunk,
                                    borderRadius: BorderRadius.circular(
                                      tokens.xs,
                                    ),
                                  ),
                                  child: Icon(
                                    item.icon,
                                    size: 15,
                                    color: selected ? c.accent : c.textBody,
                                  ),
                                ),
                              const SizedBox(width: 10),
                              Expanded(
                                child: Text(
                                  item.label,
                                  maxLines: 1,
                                  overflow: TextOverflow.ellipsis,
                                  style: UiType.textStyle(
                                    14,
                                    weight: selected
                                        ? FontWeight.w600
                                        : FontWeight.w500,
                                    color: c.textStrong,
                                  ),
                                ),
                              ),
                              if (item.detail != null) ...[
                                const SizedBox(width: 8),
                                Flexible(
                                  child: Text(
                                    item.detail!,
                                    maxLines: 1,
                                    overflow: TextOverflow.ellipsis,
                                    style: UiType.textStyle(
                                      12.5,
                                      color: c.textMuted,
                                      tnum: true,
                                    ),
                                  ),
                                ),
                              ],
                              if (item.shortcut != null) ...[
                                const SizedBox(width: 8),
                                UiKeyCap.flat(item.shortcut!),
                              ] else if (selected) ...[
                                const SizedBox(width: 8),
                                const UiKeyCap.flat('↵'),
                              ],
                            ],
                          ),
                        ),
                      ),
                    ),
                  ],
                );
              },
            ),
          ),
          Container(height: 1, color: c.borderHairline),
          Padding(
            padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 8),
            child: Row(
              children: [
                GestureDetector(
                  onTap: () {
                    widget.onClose();
                    widget.onLaunchApp?.call('settings');
                  },
                  child: MouseRegion(
                    cursor: SystemMouseCursors.click,
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Icon(
                          LucideIcons.settings,
                          size: 13,
                          color: c.textMuted,
                        ),
                        const SizedBox(width: 5),
                        Text(
                          'Settings',
                          style: UiType.textStyle(12, color: c.textBody),
                        ),
                      ],
                    ),
                  ),
                ),
                const Spacer(),
                Text('Open ↵', style: UiType.textStyle(12, color: c.textBody)),
                const SizedBox(width: 10),
                Text(
                  'Ask Ino ⌘↵',
                  style: UiType.textStyle(12, color: c.textMuted),
                ),
                const SizedBox(width: 10),
                Text('Esc', style: UiType.textStyle(12, color: c.textMuted)),
              ],
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildPalette(BuildContext context) {
    final c = UiColors.of(context);
    final entries = _buildEntries();
    final safeIndex = entries.isEmpty
        ? 0
        : _selectedIndex.clamp(0, entries.length - 1);

    final focused = Focus(
      onKeyEvent: (node, event) {
        if (event is! KeyDownEvent) return KeyEventResult.ignored;
        if (event.logicalKey == LogicalKeyboardKey.escape) {
          widget.onClose();
          return KeyEventResult.handled;
        }
        if (event.logicalKey == LogicalKeyboardKey.arrowDown &&
            entries.isNotEmpty) {
          _rebuild(
            () => _selectedIndex = (_selectedIndex + 1) % entries.length,
          );
          return KeyEventResult.handled;
        }
        if (event.logicalKey == LogicalKeyboardKey.arrowUp &&
            entries.isNotEmpty) {
          _rebuild(
            () => _selectedIndex =
                (_selectedIndex - 1 + entries.length) % entries.length,
          );
          return KeyEventResult.handled;
        }
        if (event.logicalKey == LogicalKeyboardKey.enter) {
          final isMetaOrCtrl =
              HardwareKeyboard.instance.isMetaPressed ||
              HardwareKeyboard.instance.isControlPressed;
          if (isMetaOrCtrl && _text.text.trim().isNotEmpty) {
            final prompt = _text.text.trim();
            widget.onClose();
            widget.onAskIno?.call(prompt);
            return KeyEventResult.handled;
          }
          if (entries.isNotEmpty) {
            entries[safeIndex].onRun();
            return KeyEventResult.handled;
          }
        }
        return KeyEventResult.ignored;
      },
      child: _buildSurface(context, entries, safeIndex),
    );

    if (widget.standalone) return focused;

    final screen = MediaQuery.sizeOf(context);
    final paletteWidth = (screen.width - 48).clamp(320.0, 720.0);
    final topOffset = (screen.height * 0.14).clamp(24.0, 140.0);
    return GestureDetector(
      behavior: HitTestBehavior.opaque,
      onTap: widget.onClose,
      child: Container(
        color: c.scrim,
        alignment: Alignment.topCenter,
        padding: EdgeInsets.fromLTRB(24, topOffset, 24, 24),
        child: GestureDetector(
          onTap: () {},
          child: UiFadeThroughTransition(
            contentKey: 'command-palette',
            child: ConstrainedBox(
              constraints: BoxConstraints(
                maxWidth: paletteWidth,
                maxHeight: 460,
              ),
              child: focused,
            ),
          ),
        ),
      ),
    );
  }
}
