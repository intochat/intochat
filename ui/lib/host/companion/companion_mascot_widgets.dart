part of 'companion_mascot_widget.dart';

class _InlinePromptBar extends StatelessWidget {
  const _InlinePromptBar({
    required this.controller,
    required this.focusNode,
    required this.mascotName,
    required this.onSubmit,
    required this.onCancel,
  });

  final TextEditingController controller;
  final FocusNode focusNode;
  final String mascotName;
  final ValueChanged<String> onSubmit;
  final VoidCallback onCancel;

  @override
  Widget build(BuildContext context) {
    return Container(
      key: const ValueKey('companion-inline-prompt-bar'),
      width: 320,
      height: 40,
      padding: const EdgeInsets.symmetric(horizontal: 10),
      decoration: BoxDecoration(
        color: UiColors.linearCarbonDark.page.withValues(alpha: 0.92),
        borderRadius: BorderRadius.circular(999),
        border: Border.all(color: Colors.white.withValues(alpha: 0.22)),
        boxShadow: [
          BoxShadow(
            color: Colors.black.withValues(alpha: 0.26),
            blurRadius: 14,
            offset: const Offset(0, 4),
          ),
        ],
      ),
      child: Material(
        type: MaterialType.transparency,
        child: Focus(
          onKeyEvent: (_, event) {
            if (event is KeyDownEvent &&
                event.logicalKey == LogicalKeyboardKey.escape) {
              onCancel();
              return KeyEventResult.handled;
            }
            return KeyEventResult.ignored;
          },
          child: Row(
            children: [
              const Icon(LucideIcons.pencil, size: 14, color: Colors.white70),
              const SizedBox(width: 8),
              Expanded(
                child: TextField(
                  key: const ValueKey('companion-inline-prompt-input'),
                  controller: controller,
                  focusNode: focusNode,
                  autofocus: true,
                  style: UiType.textStyle(13, color: Colors.white),
                  cursorColor: Colors.white,
                  decoration: InputDecoration(
                    isDense: true,
                    border: InputBorder.none,
                    hintText: 'Ask $mascotName…',
                    hintStyle: UiType.textStyle(13, color: Colors.white54),
                  ),
                  textInputAction: TextInputAction.send,
                  onSubmitted: onSubmit,
                ),
              ),
              InkWell(
                key: const ValueKey('companion-inline-prompt-close'),
                borderRadius: BorderRadius.circular(999),
                onTap: onCancel,
                child: const Padding(
                  padding: EdgeInsets.all(4),
                  child: Icon(LucideIcons.x, size: 14, color: Colors.white70),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

class _ToolActivityBadge extends StatelessWidget {
  const _ToolActivityBadge({required this.label});
  final String label;

  @override
  Widget build(BuildContext context) {
    return Container(
      key: const ValueKey('companion-active-tool-badge'),
      constraints: const BoxConstraints(maxWidth: 140),
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
      decoration: BoxDecoration(
        color: UiColors.linearCarbonDark.page.withValues(alpha: 0.85),
        borderRadius: BorderRadius.circular(999),
        border: Border.all(color: Colors.white.withValues(alpha: 0.20)),
      ),
      child: Text(
        label,
        maxLines: 1,
        overflow: TextOverflow.ellipsis,
        style: UiType.textStyle(
          11,
          weight: FontWeight.w500,
          color: Colors.white,
        ),
      ),
    );
  }
}

class _CompanionActionPill extends StatelessWidget {
  const _CompanionActionPill({
    required this.voiceActive,
    required this.audioLevel,
    this.onOpenPrompt,
    this.onStartVoice,
  });

  final bool voiceActive;
  final double audioLevel;
  final VoidCallback? onOpenPrompt;
  final VoidCallback? onStartVoice;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      key: const ValueKey('companion-floating-pill'),
      height: 36,
      padding: const EdgeInsets.symmetric(horizontal: 6),
      decoration: BoxDecoration(
        color: UiColors.linearCarbonDark.page.withValues(alpha: 0.85),
        borderRadius: BorderRadius.circular(999),
        border: Border.all(color: Colors.white.withValues(alpha: 0.18)),
        boxShadow: [
          BoxShadow(
            color: Colors.black.withValues(alpha: 0.22),
            blurRadius: 12,
            offset: const Offset(0, 4),
          ),
        ],
      ),
      child: Material(
        type: MaterialType.transparency,
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            _PillButton(
              buttonKey: const ValueKey('companion-pill-chat'),
              tooltip: 'Quick Ask',
              onPressed: onOpenPrompt,
              child: const Icon(
                LucideIcons.pencil,
                size: 15,
                color: Colors.white,
              ),
            ),
            Container(
              width: 1,
              height: 16,
              margin: const EdgeInsets.symmetric(horizontal: 4),
              color: Colors.white.withValues(alpha: 0.18),
            ),
            _PillButton(
              buttonKey: const ValueKey('companion-pill-voice'),
              tooltip: 'Live Voice',
              onPressed: onStartVoice,
              child: _VoiceWaveformGlyph(
                active: voiceActive,
                audioLevel: audioLevel,
                activeColor: c.accent,
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _PillButton extends StatelessWidget {
  const _PillButton({
    required this.buttonKey,
    required this.tooltip,
    required this.child,
    this.onPressed,
  });

  final Key buttonKey;
  final String tooltip;
  final Widget child;
  final VoidCallback? onPressed;

  @override
  Widget build(BuildContext context) {
    return Tooltip(
      message: tooltip,
      child: InkWell(
        key: buttonKey,
        borderRadius: BorderRadius.circular(999),
        onTap: onPressed,
        child: SizedBox(width: 36, height: 28, child: Center(child: child)),
      ),
    );
  }
}

class _VoiceWaveformGlyph extends StatelessWidget {
  const _VoiceWaveformGlyph({
    required this.active,
    required this.audioLevel,
    required this.activeColor,
  });

  final bool active;
  final double audioLevel;
  final Color activeColor;

  @override
  Widget build(BuildContext context) {
    final level = audioLevel.clamp(0.0, 1.0);
    final duration = UiMotion.effectiveDuration(
      context,
      const Duration(milliseconds: 90),
    );
    final color = active ? activeColor : Colors.white;
    final heights = active
        ? <double>[6 + level * 6, 10 + level * 8, 8 + level * 6, 5 + level * 5]
        : const <double>[6, 11, 8, 5];

    return Row(
      key: const ValueKey('companion-voice-waveform'),
      mainAxisSize: MainAxisSize.min,
      children: [
        for (final h in heights)
          AnimatedContainer(
            duration: duration,
            width: 2.5,
            height: h,
            margin: const EdgeInsets.symmetric(horizontal: 1),
            decoration: BoxDecoration(
              color: color,
              borderRadius: BorderRadius.circular(2),
            ),
          ),
      ],
    );
  }
}
