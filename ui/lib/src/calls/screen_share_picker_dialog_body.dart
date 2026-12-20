part of 'screen_share_picker_dialog.dart';

extension _ScreenSharePickerDialogBody on _ScreenSharePickerDialogState {
  Widget _buildDialog(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final items = _tab == 0 ? _screens : _windows;

    return Dialog(
      backgroundColor: UiColors.transparent,
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 720, maxHeight: 580),
        child: Container(
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(tokens.panel),
            border: Border.all(color: c.borderHairline),
            boxShadow: UiShadows.xl(c),
          ),
          padding: const EdgeInsets.all(20),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Row(
                children: [
                  Container(
                    width: 34,
                    height: 34,
                    decoration: BoxDecoration(
                      color: c.accentTint,
                      borderRadius: BorderRadius.circular(tokens.sm),
                    ),
                    child: Icon(
                      LucideIcons.monitorUp,
                      color: c.accent,
                      size: 18,
                    ),
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: Text(
                      'Share screen or window',
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.displayStyle(
                        20,
                        color: c.textStrong,
                        weight: FontWeight.w700,
                      ),
                    ),
                  ),
                  UiMixIconButton(
                    icon: LucideIcons.refreshCw,
                    tooltip: 'Refresh sources',
                    size: 28,
                    iconSize: 15,
                    onPressed: _loadSources,
                  ),
                  const SizedBox(width: 4),
                  UiMixIconButton(
                    icon: LucideIcons.x,
                    tooltip: 'Close',
                    size: 28,
                    iconSize: 16,
                    onPressed: () => Navigator.of(context).pop(),
                  ),
                ],
              ),
              const SizedBox(height: 14),
              Wrap(
                spacing: 8,
                runSpacing: 8,
                children: [
                  _TabChip(
                    label: 'Screens (${_screens.length})',
                    icon: LucideIcons.monitor,
                    selected: _tab == 0,
                    onTap: () => _rebuild(() => _tab = 0),
                  ),
                  _TabChip(
                    label: 'Windows (${_windows.length})',
                    icon: LucideIcons.appWindow,
                    selected: _tab == 1,
                    onTap: () => _rebuild(() => _tab = 1),
                  ),
                ],
              ),
              const SizedBox(height: 12),
              Expanded(
                child: _loading
                    ? Center(
                        child: Column(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            UiLottie(
                              asset: 'assets/lottie/loading_orbit.json',
                              width: 40,
                              height: 40,
                              fallbackIcon: 'monitor',
                              fallbackColor: c.accent,
                            ),
                            const SizedBox(height: 8),
                            Text(
                              'Looking for screens and windowsâ€¦',
                              style: UiType.textStyle(13, color: c.textMuted),
                            ),
                          ],
                        ),
                      )
                    : _error != null
                    ? Center(
                        child: UiErrorBoundaryCard(
                          title: 'Could not list screens or windows',
                          message: FriendlyErrorFormatter.format(
                            _error!,
                            action: 'list screens and windows',
                          ).summary,
                          detail: _error,
                          onRetry: _loadSources,
                        ),
                      )
                    : items.isEmpty
                    ? Center(
                        child: Text(
                          _tab == 0
                              ? 'No screens detected.'
                              : 'No shareable windows detected.',
                          style: UiType.textStyle(13.5, color: c.textMuted),
                        ),
                      )
                    : LayoutBuilder(
                        builder: (context, constraints) {
                          final cols = constraints.maxWidth < 480 ? 2 : 3;
                          return GridView.builder(
                            gridDelegate:
                                SliverGridDelegateWithFixedCrossAxisCount(
                                  crossAxisCount: cols,
                                  mainAxisSpacing: 10,
                                  crossAxisSpacing: 10,
                                  childAspectRatio: 1.35,
                                ),
                            itemCount: items.length,
                            itemBuilder: (context, index) {
                              final src = items[index];
                              final isSel = _selected?.id == src.id;
                              final thumb = src.thumbnail;
                              return InkWell(
                                borderRadius: BorderRadius.circular(
                                  tokens.button,
                                ),
                                onTap: () => _rebuild(() => _selected = src),
                                onDoubleTap: () => _confirm(src),
                                child: Container(
                                  decoration: BoxDecoration(
                                    color: isSel ? c.accentTint : c.surfaceSunk,
                                    borderRadius: BorderRadius.circular(
                                      tokens.button,
                                    ),
                                    border: Border.all(
                                      color: isSel
                                          ? c.accent
                                          : c.borderHairline,
                                      width: isSel ? 1.5 : 1,
                                    ),
                                  ),
                                  padding: const EdgeInsets.all(6),
                                  child: Column(
                                    crossAxisAlignment:
                                        CrossAxisAlignment.stretch,
                                    children: [
                                      Expanded(
                                        child: ClipRRect(
                                          borderRadius: BorderRadius.circular(
                                            tokens.xs,
                                          ),
                                          child:
                                              thumb != null && thumb.isNotEmpty
                                              ? Image.memory(
                                                  thumb,
                                                  fit: BoxFit.cover,
                                                )
                                              : Container(
                                                  color: c.surfacePage,
                                                  child: Icon(
                                                    _tab == 0
                                                        ? LucideIcons.monitor
                                                        : LucideIcons.appWindow,
                                                    color: c.textMuted,
                                                  ),
                                                ),
                                        ),
                                      ),
                                      const SizedBox(height: 6),
                                      Text(
                                        src.name,
                                        maxLines: 1,
                                        overflow: TextOverflow.ellipsis,
                                        style: UiType.textStyle(
                                          12,
                                          color: c.textStrong,
                                          weight: isSel
                                              ? FontWeight.w600
                                              : FontWeight.w500,
                                        ),
                                      ),
                                    ],
                                  ),
                                ),
                              );
                            },
                          );
                        },
                      ),
              ),
              const SizedBox(height: 12),
              Container(height: 1, color: c.borderHairline),
              const SizedBox(height: 12),
              Wrap(
                spacing: 12,
                runSpacing: 10,
                alignment: WrapAlignment.spaceBetween,
                crossAxisAlignment: WrapCrossAlignment.center,
                children: [
                  Wrap(
                    spacing: 14,
                    runSpacing: 8,
                    children: [
                      _TogglePill(
                        icon: LucideIcons.volume2,
                        label: 'Share system audio',
                        value: _captureAudio,
                        onChanged: (v) => _rebuild(() => _captureAudio = v),
                      ),
                      _TogglePill(
                        icon: LucideIcons.film,
                        label: 'Film / Media mode (60 fps)',
                        value: _mediaMode,
                        onChanged: (v) => _rebuild(() {
                          _mediaMode = v;
                          if (v) _captureAudio = true;
                        }),
                      ),
                    ],
                  ),
                  Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      UiMixButton.preset(
                        label: 'Cancel',
                        style: UiMixButtonStyle.secondary,
                        onPressed: () => Navigator.of(context).pop(),
                      ),
                      const SizedBox(width: 8),
                      UiMixButton.preset(
                        label: 'Share',
                        iconData: LucideIcons.monitorUp,
                        style: UiMixButtonStyle.primary,
                        onPressed: _selected == null
                            ? null
                            : () => _confirm(_selected!),
                      ),
                    ],
                  ),
                ],
              ),
            ],
          ),
        ),
      ),
    );
  }

}
