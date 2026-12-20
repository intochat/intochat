part of 'text_field.dart';

extension _UiMixFieldRender on _UiMixFieldState {
  Widget _buildField(BuildContext context) {
    final c = UiColors.of(context);
    final type = UiType.of(context);
    final tokens = UiTokens.of(context);
    final radius = tokens.fieldRadius;
    final targetHeight = widget.large ? 42.0 : tokens.inputHeight;
    final focused = _focus.hasFocus;
    final error = widget.error;
    final hasError = error != null && error.isNotEmpty;
    final borderColor = hasError
        ? c.error
        : focused
        ? c.accent
        : _hover && widget.enabled
        ? c.muted
        : c.inputBorder;
    final borderWidth = (hasError || focused) ? 1.5 : 1.0;

    final placeholder = widget.placeholder;
    final baseStyle = type.body.copyWith(
      color: widget.enabled ? c.strong : c.muted,
      fontFeatures: widget.tabularFigures
          ? const [FontFeature.tabularFigures()]
          : null,
    );
    final hintStyle = type.body.copyWith(color: c.subtle);
    final name = widget.label.isNotEmpty ? widget.label : placeholder;
    final hasText = _effectiveController.text.isNotEmpty;
    final canClear =
        widget.clearable &&
        !widget.secret &&
        !widget.multiline &&
        widget.enabled &&
        hasText;

    final Widget? resolvedSuffix =
        widget.suffix ??
        (widget.secret && widget.showSecretToggle
            ? _FieldIconAction(
                key: const ValueKey('ui_kit_field_secret_toggle'),
                tooltip: _obscured ? 'Show secret' : 'Hide secret',
                icon: _obscured ? LucideIcons.eye : LucideIcons.eyeOff,
                color: c.muted,
                enabled: widget.enabled,
                onTap: () => _rebuild(() => _obscured = !_obscured),
              )
            : canClear
            ? _FieldIconAction(
                key: const ValueKey('ui_kit_field_clear'),
                tooltip: 'Clear',
                icon: LucideIcons.x,
                color: c.muted,
                enabled: widget.enabled,
                onTap: _clearText,
              )
            : null);

    final leadingGlyph =
        widget.leadingIcon != null && widget.leadingIcon!.isNotEmpty
        ? uiIcon(widget.leadingIcon!)
        : null;
    final Widget? resolvedPrefix =
        widget.prefix ??
        (leadingGlyph != null
            ? Icon(leadingGlyph, size: 15, color: c.muted)
            : null);

    Widget nakedField = NakedTextField(
      key: widget.fieldKey,
      controller: _effectiveController,
      focusNode: _focus,
      enabled: widget.enabled,
      error: hasError,
      obscureText: widget.secret && _obscured,
      keyboardType: widget.keyboardType,
      minLines: widget.multiline ? 2 : null,
      maxLines: widget.multiline ? 5 : 1,
      textInputAction: widget.textInputAction,
      autofillHints: widget.autofillHints ?? const <String>[],
      autofocus: widget.autofocus,
      autocorrect: widget.autocorrect,
      enableSuggestions: widget.autocorrect,
      style: baseStyle,
      cursorColor: c.accent,
      cursorRadius: const Radius.circular(1),
      semanticLabel: name,
      onHoverChange: (h) {
        if (_hover != h) _rebuild(() => _hover = h);
      },
      onChanged: widget.onChanged,
      onSubmitted: widget.onSubmitted,
      builder: (context, state, editableText) => editableText,
    );

    if (placeholder != null && placeholder.isNotEmpty) {
      nakedField = Stack(
        alignment: widget.multiline ? Alignment.topLeft : Alignment.centerLeft,
        children: [
          if (!hasText)
            IgnorePointer(
              child: ExcludeSemantics(
                child: Text(
                  placeholder,
                  maxLines: widget.multiline ? 3 : 1,
                  overflow: TextOverflow.ellipsis,
                  style: hintStyle,
                ),
              ),
            ),
          nakedField,
        ],
      );
    }

    if (canClear) {
      nakedField = CallbackShortcuts(
        bindings: {
          const SingleActivator(LogicalKeyboardKey.escape): _clearText,
        },
        child: nakedField,
      );
    }

    final shadows = UiShadows.xs(uiKitShadowBase(context));
    var boxStyle = BoxStyler()
        .color(widget.enabled ? c.surface : c.recessed)
        .borderRadius(BorderRadiusGeometryMix.circular(radius))
        .border(
          BoxBorderMix.all(BorderSideMix.color(borderColor).width(borderWidth)),
        )
        .padding(
          EdgeInsetsGeometryMix.fromLTRB(
            resolvedPrefix == null ? 12 : 10,
            widget.multiline ? 8 : 0,
            resolvedSuffix == null ? 12 : 4,
            widget.multiline ? 8 : 0,
          ),
        )
        .animate(
          AnimationConfig.curve(duration: tokens.fast, curve: tokens.ease),
        );
    for (final s in shadows) {
      boxStyle = boxStyle.shadow(
        BoxShadowMix(
          color: s.color,
          blurRadius: s.blurRadius,
          spreadRadius: s.spreadRadius,
          offset: s.offset,
        ),
      );
    }

    final box = GestureDetector(
      behavior: HitTestBehavior.translucent,
      onTap: widget.enabled ? () => _focus.requestFocus() : null,
      child: Box(
        key: const ValueKey('ui_kit_field_box'),
        style: boxStyle,
        child: widget.multiline
            ? ConstrainedBox(
                constraints: const BoxConstraints(minHeight: 52),
                child: Align(alignment: Alignment.topLeft, child: nakedField),
              )
            : SizedBox(
                height: math.max(24.0, targetHeight - (borderWidth * 2)),
                child: resolvedPrefix == null && resolvedSuffix == null
                    ? Align(alignment: Alignment.centerLeft, child: nakedField)
                    : Row(
                        children: [
                          if (resolvedPrefix != null) ...[
                            resolvedPrefix,
                            const SizedBox(width: 8),
                          ],
                          Expanded(
                            child: Align(
                              alignment: Alignment.centerLeft,
                              child: nakedField,
                            ),
                          ),
                          ?resolvedSuffix,
                        ],
                      ),
              ),
      ),
    );

    final helper = widget.helper;
    return LayoutBuilder(
      builder: (context, constraints) {
        final fieldColumn = Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: constraints.hasBoundedWidth
              ? CrossAxisAlignment.stretch
              : CrossAxisAlignment.start,
          children: [
            if (widget.label.isNotEmpty) ...[
              ExcludeSemantics(
                child: Text(widget.label, style: type.fieldLabel),
              ),
              const SizedBox(height: 6),
            ],
            MouseRegion(
              onEnter: (_) => _rebuild(() => _hover = true),
              onExit: (_) => _rebuild(() => _hover = false),
              child: Stack(
                clipBehavior: Clip.none,
                children: [
                  if (focused)
                    Positioned(
                      left: -3,
                      top: -3,
                      right: -3,
                      bottom: -3,
                      child: IgnorePointer(
                        child: Box(
                          key: const ValueKey('ui_kit_field_ring'),
                          style: BoxStyler()
                              .borderRadius(
                                BorderRadiusGeometryMix.circular(radius + 3),
                              )
                              .border(
                                BoxBorderMix.all(
                                  BorderSideMix.color(
                                    hasError
                                        ? c.error.withValues(alpha: 0.30)
                                        : c.focus,
                                  ).width(3.0),
                                ),
                              ),
                        ),
                      ),
                    ),
                  box,
                ],
              ),
            ),
            if (hasError) ...[
              const SizedBox(height: 6),
              Text(error, style: type.meta.copyWith(color: c.error)),
            ] else if (helper != null) ...[
              const SizedBox(height: 6),
              Text(helper, style: type.meta),
            ],
          ],
        );
        if (constraints.hasBoundedWidth) return fieldColumn;
        return ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 280),
          child: fieldColumn,
        );
      },
    );
  }
}

class _FieldIconAction extends StatelessWidget {
  const _FieldIconAction({
    super.key,
    required this.tooltip,
    required this.icon,
    required this.color,
    required this.enabled,
    required this.onTap,
  });

  final String tooltip;
  final IconData icon;
  final Color color;
  final bool enabled;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    return Tooltip(
      message: tooltip,
      child: NakedButton(
        enabled: enabled,
        semanticLabel: tooltip,
        onPressed: enabled ? onTap : null,
        child: Box(
          style: BoxStyler().width(28).height(28),
          child: Center(child: Icon(icon, size: 15, color: color)),
        ),
      ),
    );
  }
}
