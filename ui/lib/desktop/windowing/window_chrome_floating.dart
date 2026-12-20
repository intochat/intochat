part of 'window_chrome.dart';

extension _WindowHeaderFloating on _WindowHeaderBarState {
  Widget _buildFloatingChrome(UiColors c, DesktopWindowState w) {
    return Stack(
      alignment: Alignment.center,
      children: [
        Align(
          alignment: Alignment.centerLeft,
          child: MouseRegion(
            onEnter: (_) => _rebuild(() => _hoverTrafficLights = true),
            onExit: (_) => _rebuild(() => _hoverTrafficLights = false),
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                _TrafficLight(
                  key: ValueKey('window-close-btn-${w.id}'),
                  color: c.error,
                  active: widget.focused || _hoverTrafficLights,
                  glyph: LucideIcons.x,
                  showGlyph: _hoverTrafficLights,
                  label: 'Close',
                  onTap: widget.actions.close,
                ),
                const SizedBox(width: 8),
                _TrafficLight(
                  key: ValueKey('window-minimize-btn-${w.id}'),
                  color: c.working,
                  active: widget.focused || _hoverTrafficLights,
                  glyph: LucideIcons.minus,
                  showGlyph: _hoverTrafficLights,
                  label: 'Minimise',
                  onTap: widget.actions.minimize,
                ),
                const SizedBox(width: 8),
                _TrafficLight(
                  key: ValueKey('window-zoom-btn-${w.id}'),
                  color: c.done,
                  active: widget.focused || _hoverTrafficLights,
                  glyph: widget.zoomed
                      ? LucideIcons.minimize2
                      : LucideIcons.maximize2,
                  showGlyph: _hoverTrafficLights,
                  label: 'Zoom',
                  onTap: widget.actions.toggleZoom,
                ),
              ],
            ),
          ),
        ),
        Padding(
          padding: const EdgeInsets.symmetric(horizontal: 72),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              if (w.appStatus.status.isNotEmpty) ...[
                WindowStatusDot(window: w),
                const SizedBox(width: 7),
              ],
              IcAppIcon(appId: w.appId, accentHex: w.accentHex, size: 16),
              const SizedBox(width: 7),
              Flexible(
                child: Text(
                  w.title,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    13,
                    weight: FontWeight.w600,
                    color: widget.focused ? c.textStrong : c.textMuted,
                  ),
                ),
              ),
              if (w.isPinned) ...[
                const SizedBox(width: 6),
                Tooltip(
                  message: 'Pinned on top',
                  child: Icon(
                    LucideIcons.pin,
                    key: ValueKey('window-pin-badge-${w.id}'),
                    size: 12,
                    color: c.accent,
                  ),
                ),
              ],
              if (w.sandboxStatusBadge != null) ...[
                const SizedBox(width: 6),
                TagPill(label: w.sandboxStatusBadge!, tone: TagTone.accent),
              ],
            ],
          ),
        ),
        Align(
          alignment: Alignment.centerRight,
          child: PopupMenuButton<String>(
            key: ValueKey('window-settings-btn-${w.id}'),
            tooltip: 'Window actions',
            padding: EdgeInsets.zero,
            splashRadius: 14,
            color: c.chrome,
            shape: RoundedRectangleBorder(
              borderRadius: BorderRadius.circular(UiTokens.of(context).card),
              side: BorderSide(color: c.borderHairline),
            ),
            onSelected: (value) {
              switch (value) {
                case 'snap-left':
                  _snapToHalf(left: true);
                case 'snap-right':
                  _snapToHalf(left: false);
                case 'pin':
                  widget.actions.togglePin();
                case 'reload':
                  _triggerReload(hard: false);
                case 'hard-reload':
                  _triggerReload(hard: true);
                case 'brain':
                  _showAppBrain(w);
                case 'options':
                  widget.onToggleMenu();
              }
            },
            itemBuilder: (context) => [
              if (widget.canMove) ...[
                PopupMenuItem(
                  value: 'snap-left',
                  height: 34,
                  child: Row(
                    children: [
                      Icon(LucideIcons.panelLeft, size: 14, color: c.textMuted),
                      const SizedBox(width: 10),
                      Text(
                        'Snap Left',
                        style: UiType.textStyle(12.5, color: c.textStrong),
                      ),
                    ],
                  ),
                ),
                PopupMenuItem(
                  value: 'snap-right',
                  height: 34,
                  child: Row(
                    children: [
                      Icon(
                        LucideIcons.panelRight,
                        size: 14,
                        color: c.textMuted,
                      ),
                      const SizedBox(width: 10),
                      Text(
                        'Snap Right',
                        style: UiType.textStyle(12.5, color: c.textStrong),
                      ),
                    ],
                  ),
                ),
                const PopupMenuDivider(height: 8),
              ],
              PopupMenuItem(
                value: 'pin',
                height: 34,
                child: Row(
                  children: [
                    Icon(
                      w.isPinned ? LucideIcons.pinOff : LucideIcons.pin,
                      size: 14,
                      color: w.isPinned ? c.accent : c.textMuted,
                    ),
                    const SizedBox(width: 10),
                    Text(
                      w.isPinned ? 'Unpin Window' : 'Pin on Top',
                      style: UiType.textStyle(12.5, color: c.textStrong),
                    ),
                  ],
                ),
              ),
              PopupMenuItem(
                value: 'reload',
                height: 34,
                child: Row(
                  children: [
                    Icon(LucideIcons.rotateCw, size: 14, color: c.textMuted),
                    const SizedBox(width: 10),
                    Text(
                      'Reload',
                      style: UiType.textStyle(12.5, color: c.textStrong),
                    ),
                  ],
                ),
              ),
              PopupMenuItem(
                value: 'hard-reload',
                height: 34,
                child: Row(
                  children: [
                    Icon(LucideIcons.refreshCcw, size: 14, color: c.textMuted),
                    const SizedBox(width: 10),
                    Text(
                      'Hard Restart',
                      style: UiType.textStyle(12.5, color: c.textStrong),
                    ),
                  ],
                ),
              ),
              const PopupMenuDivider(height: 8),
              PopupMenuItem(
                value: 'brain',
                height: 34,
                child: Row(
                  children: [
                    Icon(LucideIcons.activity, size: 14, color: c.textMuted),
                    const SizedBox(width: 10),
                    Text(
                      'App Inspector',
                      style: UiType.textStyle(12.5, color: c.textStrong),
                    ),
                  ],
                ),
              ),
              PopupMenuItem(
                value: 'options',
                height: 34,
                child: Row(
                  children: [
                    Icon(
                      LucideIcons.slidersHorizontal,
                      size: 14,
                      color: c.textMuted,
                    ),
                    const SizedBox(width: 10),
                    Text(
                      'Window Options…',
                      style: UiType.textStyle(12.5, color: c.textStrong),
                    ),
                  ],
                ),
              ),
            ],
            child: Container(
              width: 24,
              height: 24,
              alignment: Alignment.center,
              decoration: BoxDecoration(
                color: widget.menuOpen
                    ? c.accent.withValues(alpha: 0.14)
                    : UiColors.transparent,
                borderRadius: BorderRadius.circular(6),
              ),
              child: Icon(
                LucideIcons.moreHorizontal,
                size: 14,
                color: widget.menuOpen ? c.accent : c.textMuted,
              ),
            ),
          ),
        ),
      ],
    );
  }

}
