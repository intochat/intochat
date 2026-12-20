part of 'model_picker.dart';

extension _ModelPickerPopoverBuild on _ModelPickerPopoverState {
  Widget _buildPopover(BuildContext context) {
    final c = UiColors.of(context);
    final accent = _appleAccent(c);
    final viewport = MediaQuery.sizeOf(context);
    final width = math.min(336.0, math.max(256.0, viewport.width - 32));
    final maxListHeight = math.min(
      380.0,
      math.max(200.0, viewport.height * 0.55),
    );

    final sparkModels = [
      for (final choice in widget.models)
        if (parseModelSection(choice.section) != WireModelSection.local &&
            _isCloudSparkModel(choice))
          choice,
    ];
    final local = [
      for (final choice in widget.models)
        if (parseModelSection(choice.section) == WireModelSection.local) choice,
    ];
    final antigravity = [
      for (final choice in widget.models)
        if (_isAntigravityModel(choice)) choice,
    ];
    final byok = [
      for (final choice in widget.models)
        if (parseModelSection(choice.section) == WireModelSection.cloud &&
            !_isCloudSparkModel(choice) &&
            !_isAntigravityModel(choice))
          choice,
    ];

    final recommendedId = _resolveRecommendedModelId(sparkModels);
    final isRecommendedActive =
        widget.activeModelId == recommendedId ||
        isAutoOrSparkModelId(widget.activeModelId);

    if (_unlockingChoice case final ModelChoice target) {
      return _buildInlineKeySheet(context, c, accent, width, target);
    }

    return SizedBox(
      width: width,
      child: ConstrainedBox(
        constraints: BoxConstraints(maxHeight: maxListHeight),
        child: SingleChildScrollView(
          primary: false,
          padding: const EdgeInsets.symmetric(vertical: 8),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              _RecommendedQuickRow(
                active: isRecommendedActive,
                onTap: widget.onSelect == null
                    ? null
                    : () => widget.onSelect!(recommendedId),
              ),
              Padding(
                padding: const EdgeInsets.symmetric(
                  horizontal: 12,
                  vertical: 6,
                ),
                child: Container(height: 1, color: c.borderHairline),
              ),

              if (antigravity.isNotEmpty) ...[
                const _SectionHeader(
                  key: ValueKey('model-picker-antigravity-section'),
                  title: 'Antigravity',
                ),
                for (final choice in antigravity)
                  _ModelChoiceRow(
                    choice: choice,
                    active: choice.id == widget.activeModelId,
                    onSelect: widget.onSelect,
                    onPin: widget.onPin,
                    onUnlockKey: null,
                  ),
                Padding(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 12,
                    vertical: 6,
                  ),
                  child: Container(height: 1, color: c.borderHairline),
                ),
              ],

              const _SectionHeader(
                key: ValueKey('model-picker-local-section'),
                title: 'Installed Local Models',
              ),
              if (local.isEmpty)
                Padding(
                  padding: const EdgeInsets.fromLTRB(12, 4, 12, 6),
                  child: Text(
                    'No local models installed yet.',
                    style: UiType.textStyle(12, color: c.textMuted),
                  ),
                )
              else
                for (final choice in local)
                  _ModelChoiceRow(
                    choice: choice,
                    active: choice.id == widget.activeModelId,
                    onSelect: widget.onSelect,
                    onPin: widget.onPin,
                    onUnlockKey: null,
                  ),
              if (local.isEmpty && widget.onDownloadLocalModel != null)
                for (final gguf in _kSuggestedLocalGgufs)
                  _LocalGgufDownloadRow(
                    gguf: gguf,
                    downloading: _downloadingIds.contains(gguf.id),
                    downloaded: _downloadedIds.contains(gguf.id),
                    onDownload: () => _downloadLocal(gguf.id),
                    onUse: widget.onSelect == null
                        ? null
                        : () => widget.onSelect!(gguf.id),
                  ),

              Padding(
                padding: const EdgeInsets.symmetric(
                  horizontal: 12,
                  vertical: 6,
                ),
                child: Container(height: 1, color: c.borderHairline),
              ),

              MouseRegion(
                cursor: SystemMouseCursors.click,
                child: GestureDetector(
                  key: const ValueKey('model-picker-cloud-disclosure'),
                  behavior: HitTestBehavior.opaque,
                  onTap: () => _rebuild(() => _cloudExpanded = !_cloudExpanded),
                  child: Padding(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 12,
                      vertical: 6,
                    ),
                    child: Row(
                      children: [
                        Expanded(
                          child: Text(
                            'Cloud / BYOK',
                            style: UiType.textStyle(
                              12,
                              weight: FontWeight.w500,
                              color: c.textMuted,
                            ),
                          ),
                        ),
                        if (byok.isNotEmpty)
                          Padding(
                            padding: const EdgeInsets.only(right: 4),
                            child: Text(
                              '${byok.length}',
                              style: UiType.textStyle(11, color: c.textSubtle),
                            ),
                          ),
                        Icon(
                          _cloudExpanded
                              ? LucideIcons.chevronUp
                              : LucideIcons.chevronDown,
                          size: 13,
                          color: c.textMuted,
                        ),
                      ],
                    ),
                  ),
                ),
              ),
              if (_cloudExpanded) ...[
                if (byok.isEmpty)
                  Padding(
                    padding: const EdgeInsets.fromLTRB(12, 4, 12, 8),
                    child: Text(
                      'No Cloud / BYOK models configured yet.',
                      style: UiType.textStyle(12, color: c.textMuted),
                    ),
                  )
                else
                  for (final choice in byok)
                    _ModelChoiceRow(
                      choice: choice,
                      active: choice.id == widget.activeModelId,
                      onSelect: widget.onSelect,
                      onPin: widget.onPin,
                      onUnlockKey:
                          (widget.onSaveProviderKey != null &&
                              resolveKeyedProviderId(choice) != null)
                          ? () => _rebuild(() {
                              _unlockingChoice = choice;
                              _apiKeyCtrl.clear();
                              _keyError = null;
                            })
                          : widget.onOpenApiKeys,
                    ),
                if (widget.onOpenApiKeys != null)
                  MouseRegion(
                    cursor: SystemMouseCursors.click,
                    child: GestureDetector(
                      key: const ValueKey('model-picker-footer-api-keys'),
                      behavior: HitTestBehavior.opaque,
                      onTap: widget.onOpenApiKeys,
                      child: Padding(
                        padding: const EdgeInsets.fromLTRB(12, 6, 12, 4),
                        child: Row(
                          children: [
                            Icon(LucideIcons.keyRound, size: 13, color: accent),
                            const SizedBox(width: 7),
                            Expanded(
                              child: Text(
                                'Manage Vault & API keys',
                                style: UiType.textStyle(
                                  12,
                                  weight: FontWeight.w600,
                                  color: accent,
                                ),
                              ),
                            ),
                            Icon(
                              LucideIcons.chevronRight,
                              size: 13,
                              color: c.textMuted,
                            ),
                          ],
                        ),
                      ),
                    ),
                  ),
              ],
            ],
          ),
        ),
      ),
    );
  }

}
