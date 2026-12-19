part of 'call_stage_view.dart';

extension _CallStageViewDevicePanel on _CallStageViewState {
  Widget _buildInlineDevicePanel(UiColors c) {
    final (title, devices, selected, onSelect) = switch (_openMenu) {
      _DeviceMenuKind.mic => (
        'Microphone',
        _devices.audioInputs,
        _devices.selectedAudioInput,
        _devices.selectAudioInput,
      ),
      _DeviceMenuKind.speaker => (
        'Speaker',
        _devices.audioOutputs,
        _devices.selectedAudioOutput,
        _devices.selectAudioOutput,
      ),
      _DeviceMenuKind.camera => (
        'Camera',
        _devices.videoInputs,
        _devices.selectedVideoInput,
        _devices.selectVideoInput,
      ),
      _DeviceMenuKind.none => (
        '',
        const <MediaDevice>[],
        null,
        _devices.selectAudioInput,
      ),
    };

    final emptyLabel = (_openMenu == _DeviceMenuKind.speaker && kIsWeb)
        ? 'Using browser system default output'
        : 'No $title devices found';

    return ConstrainedBox(
      constraints: const BoxConstraints(maxWidth: 360, maxHeight: 280),
      child: Material(
        color: c.surfaceCard,
        elevation: 12,
        borderRadius: BorderRadius.circular(UiRadius.card),
        child: Container(
          decoration: BoxDecoration(
            borderRadius: BorderRadius.circular(UiRadius.card),
            border: Border.all(color: c.borderHairline),
          ),
          padding: const EdgeInsets.symmetric(vertical: 8),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Padding(
                padding: const EdgeInsets.fromLTRB(14, 4, 14, 8),
                child: Text(
                  title.toUpperCase(),
                  style: UiType.textStyle(
                    11.5,
                    weight: FontWeight.w700,
                    color: c.textMuted,
                    letterSpacing: 0.6,
                  ),
                ),
              ),
              if (devices.isEmpty)
                Padding(
                  padding: const EdgeInsets.fromLTRB(14, 4, 14, 10),
                  child: Text(
                    emptyLabel,
                    style: UiType.textStyle(13, color: c.textMuted),
                  ),
                )
              else
                Flexible(
                  child: ListView.builder(
                    shrinkWrap: true,
                    itemCount: devices.length,
                    itemBuilder: (ctx, index) {
                      final d = devices[index];
                      final isSelected = selected?.deviceId == d.deviceId;
                      return InkWell(
                        onTap: () {
                          unawaited(onSelect(d));
                          _updateState(() => _openMenu = _DeviceMenuKind.none);
                        },
                        child: Padding(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 14,
                            vertical: 10,
                          ),
                          child: Row(
                            children: [
                              Icon(
                                isSelected
                                    ? LucideIcons.check
                                    : LucideIcons.circle,
                                size: 14,
                                color: isSelected
                                    ? c.accent
                                    : UiColors.transparent,
                              ),
                              const SizedBox(width: 10),
                              Expanded(
                                child: Text(
                                  d.label.isNotEmpty
                                      ? d.label
                                      : (d.deviceId.isNotEmpty
                                            ? d.deviceId
                                            : '$title ${index + 1}'),
                                  overflow: TextOverflow.ellipsis,
                                  style: UiType.textStyle(
                                    13,
                                    color: c.textStrong,
                                    weight: isSelected
                                        ? FontWeight.w600
                                        : FontWeight.w400,
                                  ),
                                ),
                              ),
                            ],
                          ),
                        ),
                      );
                    },
                  ),
                ),
            ],
          ),
        ),
      ),
    );
  }
}
