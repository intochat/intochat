part of 'desktop_overlays.dart';

class DesktopWindowSummary {
  const DesktopWindowSummary({
    required this.windowId,
    required this.numericId,
    required this.appId,
    required this.title,
    this.minimized = false,
    this.isPinned = true,
  });

  final String windowId;
  final int numericId;
  final String appId;
  final String title;
  final bool minimized;
  final bool isPinned;
}

class AltBacktickWindowSwitcher extends StatelessWidget {
  const AltBacktickWindowSwitcher({
    super.key,
    required this.windows,
    required this.selectedIndex,
    required this.onSelectWindow,
    required this.onCancel,
  });

  final List<DesktopWindowSummary> windows;
  final int selectedIndex;
  final ValueChanged<DesktopWindowSummary> onSelectWindow;
  final VoidCallback onCancel;

  @override
  Widget build(BuildContext context) {
    if (windows.isEmpty) return const SizedBox.shrink();
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);

    return GestureDetector(
      key: const ValueKey('desktop-window-switcher'),
      behavior: HitTestBehavior.opaque,
      onTap: onCancel,
      child: ColoredBox(
        color: c.scrim,
        child: Center(
          child: UiFadeThroughTransition(
            contentKey: 'window-switcher',
            child: ClipRRect(
              borderRadius: BorderRadius.circular(tokens.panel),
              child: BackdropFilter(
                filter: ImageFilter.blur(sigmaX: 30, sigmaY: 30),
                child: Container(
                  padding: const EdgeInsets.all(14),
                  decoration: BoxDecoration(
                    color: c.chrome,
                    borderRadius: BorderRadius.circular(tokens.panel),
                    border: Border.all(
                      color: c.isGlass ? c.specularBorder : c.chromeBorder,
                    ),
                    boxShadow: UiShadows.xl(c),
                  ),
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      SingleChildScrollView(
                        scrollDirection: Axis.horizontal,
                        child: Row(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            for (var i = 0; i < windows.length; i++) ...[
                              if (i > 0) const SizedBox(width: 10),
                              _WindowThumb(
                                window: windows[i],
                                selected: i == selectedIndex,
                                onTap: () => onSelectWindow(windows[i]),
                              ),
                            ],
                          ],
                        ),
                      ),
                      const SizedBox(height: 10),
                      Row(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          const UiKeyCap.flat('⌥`'),
                          const SizedBox(width: 6),
                          Text(
                            'Release ⌥ to switch  ·  ',
                            style: UiType.textStyle(12, color: c.textMuted),
                          ),
                          const UiKeyCap.flat('Esc'),
                          const SizedBox(width: 5),
                          Text(
                            'to cancel',
                            style: UiType.textStyle(12, color: c.textMuted),
                          ),
                        ],
                      ),
                    ],
                  ),
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}

class _WindowThumb extends StatefulWidget {
  const _WindowThumb({
    required this.window,
    required this.selected,
    required this.onTap,
  });

  final DesktopWindowSummary window;
  final bool selected;
  final VoidCallback onTap;

  @override
  State<_WindowThumb> createState() => _WindowThumbState();
}

class _WindowThumbState extends State<_WindowThumb> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final sel = widget.selected;
    return MouseRegion(
      cursor: SystemMouseCursors.click,
      onEnter: (_) => setState(() => _hover = true),
      onExit: (_) => setState(() => _hover = false),
      child: GestureDetector(
        onTap: widget.onTap,
        child: Container(
          width: 168,
          padding: const EdgeInsets.all(10),
          decoration: BoxDecoration(
            color: sel
                ? c.accentTint
                : (_hover ? c.surfaceSunk : c.surfaceCard),
            borderRadius: BorderRadius.circular(UiTokens.of(context).card),
            border: Border.all(
              color: sel ? c.accent : c.borderHairline,
              width: sel ? 2 : 1,
            ),
          ),
          child: Column(
            children: [
              Container(
                height: 92,
                decoration: BoxDecoration(
                  color: c.surfacePage,
                  borderRadius: BorderRadius.circular(UiTokens.of(context).sm),
                  border: Border.all(color: c.borderHairline),
                ),
                child: Column(
                  children: [
                    Container(
                      height: 16,
                      padding: const EdgeInsets.symmetric(horizontal: 6),
                      decoration: BoxDecoration(
                        color: sel ? c.titleBarFocused : c.titleBarBlurred,
                        borderRadius: BorderRadius.vertical(
                          top: Radius.circular(UiTokens.of(context).sm - 1),
                        ),
                      ),
                      child: Row(
                        children: [
                          Container(
                            width: 5,
                            height: 5,
                            decoration: BoxDecoration(
                              color: sel ? c.error : c.borderInput,
                              shape: BoxShape.circle,
                            ),
                          ),
                          const SizedBox(width: 3),
                          Container(
                            width: 5,
                            height: 5,
                            decoration: BoxDecoration(
                              color: sel ? c.working : c.borderInput,
                              shape: BoxShape.circle,
                            ),
                          ),
                          const SizedBox(width: 3),
                          Container(
                            width: 5,
                            height: 5,
                            decoration: BoxDecoration(
                              color: sel ? c.done : c.borderInput,
                              shape: BoxShape.circle,
                            ),
                          ),
                          const SizedBox(width: 6),
                          Expanded(
                            child: Text(
                              widget.window.title,
                              overflow: TextOverflow.ellipsis,
                              style: UiType.textStyle(11.5, color: c.textMuted),
                            ),
                          ),
                        ],
                      ),
                    ),
                    Expanded(
                      child: Center(
                        child: IcAppIcon(appId: widget.window.appId, size: 30),
                      ),
                    ),
                  ],
                ),
              ),
              const SizedBox(height: 8),
              Text(
                widget.window.title,
                overflow: TextOverflow.ellipsis,
                style: UiType.textStyle(
                  12.5,
                  weight: FontWeight.w600,
                  color: c.textStrong,
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
