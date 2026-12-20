part of 'model_picker.dart';

class ModelPickerPopover extends StatefulWidget {
  const ModelPickerPopover({
    super.key,
    required this.models,
    this.activeModelId,
    this.onSelect,
    this.onPin,
    this.onSaveProviderKey,
    this.onOpenApiKeys,
    this.onDownloadLocalModel,
  });

  final List<ModelChoice> models;
  final String? activeModelId;
  final ValueChanged<String>? onSelect;
  final ValueChanged<String>? onPin;
  final ProviderKeySaver? onSaveProviderKey;
  final VoidCallback? onOpenApiKeys;
  final Future<void> Function(String modelId)? onDownloadLocalModel;

  @override
  State<ModelPickerPopover> createState() => _ModelPickerPopoverState();
}

class _ModelPickerPopoverState extends State<ModelPickerPopover> {
  bool _cloudExpanded = false;
  ModelChoice? _unlockingChoice;
  final TextEditingController _apiKeyCtrl = TextEditingController();
  bool _savingKey = false;
  String? _keyError;
  final Set<String> _downloadingIds = <String>{};
  final Set<String> _downloadedIds = <String>{};

  @override
  void initState() {
    super.initState();
    final hasLocal = widget.models.any(
      (m) => parseModelSection(m.section) == WireModelSection.local,
    );
    final activeId = widget.activeModelId;
    final activeIsCloudByok =
        activeId != null &&
        widget.models.any(
          (m) =>
              m.id == activeId &&
              parseModelSection(m.section) == WireModelSection.cloud &&
              !_isCloudSparkModel(m) &&
              !_isAntigravityModel(m),
        );
    _cloudExpanded = activeIsCloudByok || !hasLocal;
  }

  Future<void> _downloadLocal(String modelId) async {
    final downloader = widget.onDownloadLocalModel;
    if (downloader == null || _downloadingIds.contains(modelId)) return;
    setState(() => _downloadingIds.add(modelId));
    try {
      await downloader(modelId);
      if (mounted) {
        setState(() {
          _downloadingIds.remove(modelId);
          _downloadedIds.add(modelId);
        });
      }
    } catch (_) {
      if (mounted) {
        setState(() => _downloadingIds.remove(modelId));
      }
    }
  }

  @override
  void dispose() {
    _apiKeyCtrl.dispose();
    super.dispose();
  }

  Future<void> _submitInlineKey() async {
    final target = _unlockingChoice;
    final saver = widget.onSaveProviderKey;
    if (target == null || saver == null || _savingKey) return;
    final providerId = resolveKeyedProviderId(target);
    final key = _apiKeyCtrl.text.trim();
    if (providerId == null || key.isEmpty) {
      setState(() => _keyError = 'Paste a valid API key.');
      return;
    }
    setState(() {
      _savingKey = true;
      _keyError = null;
    });
    try {
      await saver(providerId, key);
      if (mounted && widget.onSelect != null) {
        widget.onSelect!(target.id);
      }
    } catch (_) {
      if (mounted) {
        setState(() {
          _savingKey = false;
          _keyError =
              'Could not save key. Save your brain first or check Vault.';
        });
      }
    }
  }

  String _resolveRecommendedModelId(List<ModelChoice> sparkModels) {
    for (final m in widget.models) {
      if (isAutoModelId(m.id) && m.available) return m.id;
    }
    for (final m in sparkModels) {
      if (m.available) return m.id;
    }
    return 'intochat/spark-free';
  }

  @override
  Widget build(BuildContext context) {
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
                  onTap: () => setState(() => _cloudExpanded = !_cloudExpanded),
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
                          ? () => setState(() {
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

  Widget _buildInlineKeySheet(
    BuildContext context,
    UiColors c,
    Color accent,
    double width,
    ModelChoice target,
  ) {
    final providerId = resolveKeyedProviderId(target) ?? 'provider';
    return SizedBox(
      width: width,
      child: Padding(
        padding: const EdgeInsets.all(12),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Row(
              children: [
                GestureDetector(
                  key: const ValueKey('model-picker-inline-key-back'),
                  onTap: _savingKey
                      ? null
                      : () => setState(() {
                          _unlockingChoice = null;
                          _apiKeyCtrl.clear();
                          _keyError = null;
                        }),
                  child: Icon(
                    LucideIcons.arrowLeft,
                    size: 15,
                    color: c.textMuted,
                  ),
                ),
                const SizedBox(width: 8),
                Expanded(
                  child: Text(
                    'Unlock ${target.label}',
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      13,
                      weight: FontWeight.w600,
                      color: c.textStrong,
                    ),
                  ),
                ),
              ],
            ),
            const SizedBox(height: 6),
            Text(
              'Paste your ${providerId.toUpperCase()} API key to seal in your personal Brain Vault.',
              style: UiType.textStyle(11.5, color: c.textMuted),
            ),
            const SizedBox(height: 10),
            TextField(
              key: const ValueKey('model-picker-inline-key-input'),
              controller: _apiKeyCtrl,
              obscureText: true,
              autofocus: true,
              enabled: !_savingKey,
              onSubmitted: (_) => _submitInlineKey(),
              style: UiType.textStyle(12.5, color: c.textStrong),
              decoration: InputDecoration(
                isDense: true,
                hintText: 'API key…',
                hintStyle: UiType.textStyle(12.5, color: c.textSubtle),
                contentPadding: const EdgeInsets.symmetric(
                  horizontal: 10,
                  vertical: 9,
                ),
                filled: true,
                fillColor: _appleTile2(c),
                border: OutlineInputBorder(
                  borderRadius: BorderRadius.circular(UiTokens.of(context).sm),
                  borderSide: BorderSide(color: c.borderInput),
                ),
              ),
            ),
            if (_keyError != null) ...[
              const SizedBox(height: 6),
              Text(_keyError!, style: UiType.textStyle(11.5, color: c.error)),
            ],
            const SizedBox(height: 10),
            Row(
              mainAxisAlignment: MainAxisAlignment.spaceBetween,
              children: [
                if (widget.onOpenApiKeys != null)
                  Flexible(
                    child: TextButton(
                      key: const ValueKey('model-picker-open-vault-btn'),
                      style: TextButton.styleFrom(
                        padding: const EdgeInsets.symmetric(
                          horizontal: 6,
                          vertical: 6,
                        ),
                        minimumSize: Size.zero,
                        tapTargetSize: MaterialTapTargetSize.shrinkWrap,
                      ),
                      onPressed: _savingKey ? null : widget.onOpenApiKeys,
                      child: Text(
                        'Vault & API keys →',
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.textStyle(
                          11.5,
                          weight: FontWeight.w600,
                          color: accent,
                        ),
                      ),
                    ),
                  )
                else
                  const SizedBox.shrink(),
                const SizedBox(width: 8),
                FilledButton(
                  key: const ValueKey('model-picker-save-key-btn'),
                  style: FilledButton.styleFrom(
                    backgroundColor: _kApplePrimary,
                    padding: const EdgeInsets.symmetric(
                      horizontal: 12,
                      vertical: 8,
                    ),
                    minimumSize: Size.zero,
                    tapTargetSize: MaterialTapTargetSize.shrinkWrap,
                  ),
                  onPressed: _savingKey ? null : _submitInlineKey,
                  child: Text(
                    _savingKey ? 'Saving…' : 'Save & Use',
                    style: UiType.textStyle(
                      12,
                      weight: FontWeight.w600,
                      color: Colors.white,
                    ),
                  ),
                ),
              ],
            ),
          ],
        ),
      ),
    );
  }
}

class _RecommendedQuickRow extends StatelessWidget {
  const _RecommendedQuickRow({required this.active, required this.onTap});

  final bool active;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final accent = _appleAccent(c);
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 8),
      child: MouseRegion(
        cursor: onTap != null
            ? SystemMouseCursors.click
            : SystemMouseCursors.basic,
        child: GestureDetector(
          key: const ValueKey('model-picker-recommended-row'),
          behavior: HitTestBehavior.opaque,
          onTap: onTap,
          child: Container(
            padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 9),
            decoration: BoxDecoration(
              color: active ? accent.withValues(alpha: 0.14) : _appleTile2(c),
              borderRadius: BorderRadius.circular(10),
              border: Border.all(
                color: active
                    ? accent.withValues(alpha: 0.55)
                    : c.borderHairline,
              ),
            ),
            child: Row(
              children: [
                Container(
                  width: 8,
                  height: 8,
                  decoration: BoxDecoration(
                    shape: BoxShape.circle,
                    color: accent,
                  ),
                ),
                const SizedBox(width: 9),
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        'Recommended',
                        style: UiType.textStyle(
                          13,
                          weight: FontWeight.w600,
                          color: c.textStrong,
                        ),
                      ),
                      const SizedBox(height: 1),
                      Text(
                        'Auto: Local <2s else Spark',
                        style: UiType.textStyle(11.5, color: c.textMuted),
                      ),
                    ],
                  ),
                ),
                if (active) Icon(LucideIcons.check, size: 14, color: accent),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

class _SectionHeader extends StatelessWidget {
  const _SectionHeader({super.key, required this.title});

  final String title;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.fromLTRB(12, 2, 12, 4),
      child: Text(
        title,
        style: UiType.textStyle(
          11.5,
          weight: FontWeight.w600,
          color: c.textSubtle,
        ),
      ),
    );
  }
}

class _ModelChoiceRow extends StatefulWidget {
  const _ModelChoiceRow({
    required this.choice,
    required this.active,
    this.onSelect,
    this.onPin,
    this.onUnlockKey,
  });

  final ModelChoice choice;
  final bool active;
  final ValueChanged<String>? onSelect;
  final ValueChanged<String>? onPin;
  final VoidCallback? onUnlockKey;

  @override
  State<_ModelChoiceRow> createState() => _ModelChoiceRowState();
}

class _ModelChoiceRowState extends State<_ModelChoiceRow> {
  bool _hovered = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final accent = _appleAccent(c);
    final choice = widget.choice;
    final note = choice.note?.trim();
    final hasNote = note != null && note.isNotEmpty;
    final isInstallable = !choice.available && isInstallableModelNote(note);
    final canUnlockKey =
        !choice.available &&
        !isInstallable &&
        widget.onUnlockKey != null &&
        (isApiKeyModelNote(note) || resolveKeyedProviderId(choice) != null);
    final canChoose =
        (choice.available || isInstallable) && widget.onSelect != null;
    final canInteract = canChoose || canUnlockKey;
    final canPin = (choice.available || isInstallable) && widget.onPin != null;
    final spec = BrandVisuals.fromNode(
      label: choice.label,
      iconKey: choice.icon,
    );
    final progress = choice.progress;

    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 1),
      child: MouseRegion(
        onEnter: canInteract ? (_) => setState(() => _hovered = true) : null,
        onExit: canInteract ? (_) => setState(() => _hovered = false) : null,
        child: Container(
          key: ValueKey('model-row:${choice.id}'),
          decoration: BoxDecoration(
            color: widget.active
                ? accent.withValues(alpha: 0.14)
                : (_hovered && canInteract
                      ? _appleTile2(c)
                      : Colors.transparent),
            borderRadius: BorderRadius.circular(UiTokens.of(context).sm),
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Row(
                crossAxisAlignment: CrossAxisAlignment.center,
                children: [
                  Expanded(
                    child: MouseRegion(
                      cursor: canInteract
                          ? SystemMouseCursors.click
                          : SystemMouseCursors.basic,
                      child: GestureDetector(
                        behavior: HitTestBehavior.opaque,
                        onTap: canChoose
                            ? () => widget.onSelect!(choice.id)
                            : (canUnlockKey ? widget.onUnlockKey : null),
                        child: Padding(
                          padding: const EdgeInsets.fromLTRB(8, 7, 6, 7),
                          child: Opacity(
                            opacity: choice.available ? 1.0 : 0.55,
                            child: Row(
                              crossAxisAlignment: CrossAxisAlignment.center,
                              children: [
                                IcBrandIcon(spec: spec, size: 15),
                                const SizedBox(width: 8),
                                Expanded(
                                  child: Column(
                                    mainAxisSize: MainAxisSize.min,
                                    crossAxisAlignment:
                                        CrossAxisAlignment.start,
                                    children: [
                                      Row(
                                        children: [
                                          Flexible(
                                            child: Text(
                                              choice.label,
                                              maxLines: 1,
                                              overflow: TextOverflow.ellipsis,
                                              style: UiType.textStyle(
                                                13,
                                                weight: widget.active
                                                    ? FontWeight.w600
                                                    : FontWeight.w500,
                                                color: c.textStrong,
                                              ),
                                            ),
                                          ),
                                          if (widget.active) ...[
                                            const SizedBox(width: 5),
                                            Icon(
                                              LucideIcons.check,
                                              size: 13,
                                              color: accent,
                                            ),
                                          ],
                                        ],
                                      ),
                                      if (hasNote) ...[
                                        const SizedBox(height: 1),
                                        Text(
                                          canUnlockKey
                                              ? '$note · Click to add →'
                                              : note,
                                          maxLines: 2,
                                          overflow: TextOverflow.ellipsis,
                                          style: UiType.textStyle(
                                            11.5,
                                            weight: canUnlockKey
                                                ? FontWeight.w600
                                                : FontWeight.w400,
                                            color: canUnlockKey
                                                ? accent
                                                : c.textMuted,
                                          ),
                                        ),
                                      ],
                                    ],
                                  ),
                                ),
                              ],
                            ),
                          ),
                        ),
                      ),
                    ),
                  ),
                  if (isInstallable && widget.onSelect != null)
                    Padding(
                      padding: const EdgeInsets.only(right: 4),
                      child: GestureDetector(
                        key: ValueKey('model-install:${choice.id}'),
                        behavior: HitTestBehavior.opaque,
                        onTap: () => widget.onSelect!(choice.id),
                        child: Container(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 7,
                            vertical: 4,
                          ),
                          decoration: BoxDecoration(
                            color: accent.withValues(alpha: 0.14),
                            borderRadius: BorderRadius.circular(
                              UiTokens.of(context).xs,
                            ),
                            border: Border.all(
                              color: accent.withValues(alpha: 0.35),
                            ),
                          ),
                          child: Row(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              Icon(
                                LucideIcons.download,
                                size: 11.5,
                                color: accent,
                              ),
                              const SizedBox(width: 4),
                              Text(
                                'Install',
                                style: UiType.textStyle(
                                  11.5,
                                  weight: FontWeight.w600,
                                  color: accent,
                                ),
                              ),
                            ],
                          ),
                        ),
                      ),
                    ),
                  if (widget.onPin != null)
                    Padding(
                      padding: const EdgeInsets.only(right: 6),
                      child: Tooltip(
                        message: 'Set ${choice.label} as default for new chats',
                        child: GestureDetector(
                          key: ValueKey('model-pin:${choice.id}'),
                          behavior: HitTestBehavior.opaque,
                          onTap: canPin ? () => widget.onPin!(choice.id) : null,
                          child: Container(
                            padding: const EdgeInsets.symmetric(
                              horizontal: 7,
                              vertical: 4,
                            ),
                            decoration: BoxDecoration(
                              color: _hovered && canPin
                                  ? _appleTile1(c)
                                  : _appleTile2(c),
                              borderRadius: BorderRadius.circular(
                                UiTokens.of(context).xs,
                              ),
                              border: Border.all(color: c.borderHairline),
                            ),
                            child: Text(
                              'Default',
                              style: UiType.textStyle(
                                11,
                                weight: FontWeight.w500,
                                color: canPin ? c.textMuted : c.textSubtle,
                              ),
                            ),
                          ),
                        ),
                      ),
                    ),
                ],
              ),
              if (progress != null)
                Padding(
                  padding: const EdgeInsets.fromLTRB(8, 0, 8, 5),
                  child: ClipRRect(
                    borderRadius: BorderRadius.circular(999),
                    child: LinearProgressIndicator(
                      value: progress.isNaN ? null : progress.clamp(0.0, 1.0),
                      minHeight: 3,
                      color: accent,
                      backgroundColor: _appleTile2(c),
                    ),
                  ),
                ),
            ],
          ),
        ),
      ),
    );
  }
}

class _LocalGgufDownloadRow extends StatelessWidget {
  const _LocalGgufDownloadRow({
    required this.gguf,
    required this.downloading,
    required this.downloaded,
    required this.onDownload,
    required this.onUse,
  });

  final _SuggestedLocalGguf gguf;
  final bool downloading;
  final bool downloaded;
  final VoidCallback onDownload;
  final VoidCallback? onUse;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final accent = _appleAccent(c);
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 3),
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
        decoration: BoxDecoration(
          color: _appleTile2(c),
          borderRadius: BorderRadius.circular(8),
          border: Border.all(color: c.borderHairline),
        ),
        child: Row(
          children: [
            Icon(LucideIcons.hardDrive, size: 14, color: c.textMuted),
            const SizedBox(width: 8),
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    gguf.label,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      12,
                      weight: FontWeight.w600,
                      color: c.textStrong,
                    ),
                  ),
                  Text(
                    '${gguf.sizeLabel} · ${gguf.ramLabel}',
                    style: UiType.textStyle(11, color: c.textMuted),
                  ),
                ],
              ),
            ),
            const SizedBox(width: 8),
            if (downloaded && onUse != null)
              TextButton(
                style: TextButton.styleFrom(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 8,
                    vertical: 4,
                  ),
                  minimumSize: Size.zero,
                  tapTargetSize: MaterialTapTargetSize.shrinkWrap,
                ),
                onPressed: onUse,
                child: Text(
                  'Use',
                  style: UiType.textStyle(
                    11.5,
                    weight: FontWeight.w600,
                    color: accent,
                  ),
                ),
              )
            else
              OutlinedButton(
                key: ValueKey('model-picker-download-${gguf.id}'),
                style: OutlinedButton.styleFrom(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 8,
                    vertical: 5,
                  ),
                  minimumSize: Size.zero,
                  tapTargetSize: MaterialTapTargetSize.shrinkWrap,
                  side: BorderSide(color: c.borderInput),
                ),
                onPressed: downloading ? null : onDownload,
                child: Text(
                  downloading ? 'Downloading…' : 'Download',
                  style: UiType.textStyle(
                    11,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
              ),
          ],
        ),
      ),
    );
  }
}
