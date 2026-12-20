part of 'model_picker.dart';

extension _ModelPickerInlineKey on _ModelPickerPopoverState {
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
                      : () => _rebuild(() {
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
                hintText: 'API keyÃ¢â‚¬Â¦',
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
                        'Vault & API keys Ã¢â€ â€™',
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
                    _savingKey ? 'SavingÃ¢â‚¬Â¦' : 'Save & Use',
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
