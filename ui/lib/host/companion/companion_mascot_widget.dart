import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../../src/widgets/ino/ino_orb_v2.dart';

/// Canonical logical size for the desktop companion overlay (`148×164`).
const Size kCompanionMascotSize = Size(148, 164);

/// Expanded logical size when the inline Quick Ask prompt bar is open (`340×176`).
const Size kCompanionMascotExpandedSize = Size(340, 176);

/// Supported mascot identifiers.
const List<String> kCompanionMascotIds = <String>['ino', 'sizzy', 'yasya'];

/// Frameless transparent desktop companion widget (Option 3B):
/// animated mascot on top + sleek dark translucent floating pill
/// `[ ✎ Quick Ask | 🎙 Live Voice ]` that expands inline into a prompt bar,
/// with OS-native drag (`onStartDrag`), right-click context menu, and a live
/// `activeToolLabel` badge when `stateName == 'acting'`.
class CompanionMascotWidget extends StatefulWidget {
  const CompanionMascotWidget({
    super.key,
    this.mascotId = 'ino',
    this.stateName = 'idle',
    this.audioLevel = 0.0,
    this.activeToolLabel,
    this.onOpenChat,
    this.onSubmitPrompt,
    this.onResizeWindow,
    this.onStartVoice,
    this.onSwitchMascot,
    this.onSleep,
    this.onHideToTray,
    this.onOpenSettings,
    this.onStartDrag,
    this.onDragDelta,
    this.onSnapToEdge,
  });

  final String mascotId;
  final String stateName;
  final double audioLevel;
  final String? activeToolLabel;
  final VoidCallback? onOpenChat;
  final ValueChanged<String>? onSubmitPrompt;
  final ValueChanged<Size>? onResizeWindow;
  final VoidCallback? onStartVoice;
  final ValueChanged<String>? onSwitchMascot;
  final VoidCallback? onSleep;
  final VoidCallback? onHideToTray;
  final VoidCallback? onOpenSettings;
  final VoidCallback? onStartDrag;
  final ValueChanged<Offset>? onDragDelta;
  final ValueChanged<Offset>? onSnapToEdge;

  /// Maps any 8-state companion string to the nearest [InoPersonaState].
  static InoPersonaState mapPersonaState(String stateName) =>
      switch (stateName) {
        'listening' => InoPersonaState.listening,
        'thinking' => InoPersonaState.thinking,
        'speaking' => InoPersonaState.speaking,
        'acting' => InoPersonaState.acting,
        'happy' => InoPersonaState.happy,
        'sleeping' => InoPersonaState.sleeping,
        'error' => InoPersonaState.error,
        _ => InoPersonaState.idle,
      };

  static bool isVoiceActiveState(String stateName) =>
      stateName == 'listening' ||
      stateName == 'thinking' ||
      stateName == 'acting' ||
      stateName == 'speaking';

  static String displayNameFor(String mascotId) => switch (mascotId) {
    'sizzy' => 'Sizzy',
    'yasya' => 'Yasya',
    _ => 'Ino',
  };

  @override
  State<CompanionMascotWidget> createState() => _CompanionMascotWidgetState();
}

class _CompanionMascotWidgetState extends State<CompanionMascotWidget> {
  bool _hovered = false;
  bool _promptExpanded = false;
  Offset _dragAccumulated = Offset.zero;
  final TextEditingController _promptController = TextEditingController();
  final FocusNode _promptFocus = FocusNode();

  double get _pillOpacity =>
      (_hovered ||
          _promptExpanded ||
          CompanionMascotWidget.isVoiceActiveState(widget.stateName))
      ? 1.0
      : 0.72;

  @override
  void dispose() {
    _promptController.dispose();
    _promptFocus.dispose();
    super.dispose();
  }

  void _expandPrompt() {
    if (_promptExpanded) {
      _promptFocus.requestFocus();
      return;
    }
    setState(() => _promptExpanded = true);
    widget.onResizeWindow?.call(kCompanionMascotExpandedSize);
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted) _promptFocus.requestFocus();
    });
  }

  void _collapsePrompt() {
    if (!_promptExpanded) return;
    _promptController.clear();
    _promptFocus.unfocus();
    setState(() => _promptExpanded = false);
    widget.onResizeWindow?.call(kCompanionMascotSize);
  }

  void _submitPrompt(String raw) {
    final text = raw.trim();
    _collapsePrompt();
    if (text.isEmpty) return;
    widget.onSubmitPrompt?.call(text);
  }

  Future<void> _showContextMenu(Offset globalPosition) async {
    final selected = await showMenu<String>(
      context: context,
      position: RelativeRect.fromLTRB(
        globalPosition.dx,
        globalPosition.dy,
        globalPosition.dx + 1,
        globalPosition.dy + 1,
      ),
      items: <PopupMenuEntry<String>>[
        for (final id in kCompanionMascotIds)
          PopupMenuItem<String>(
            value: 'mascot:$id',
            child: Text(
              'Switch Mascot: ${CompanionMascotWidget.displayNameFor(id)}',
            ),
          ),
        const PopupMenuDivider(),
        const PopupMenuItem<String>(value: 'sleep', child: Text('Sleep')),
        const PopupMenuItem<String>(value: 'hide', child: Text('Hide to Tray')),
        const PopupMenuItem<String>(value: 'settings', child: Text('Settings')),
      ],
    );
    if (!mounted || selected == null) return;
    if (selected.startsWith('mascot:')) {
      widget.onSwitchMascot?.call(selected.substring('mascot:'.length));
      return;
    }
    switch (selected) {
      case 'sleep':
        widget.onSleep?.call();
      case 'hide':
        widget.onHideToTray?.call();
      case 'settings':
        widget.onOpenSettings?.call();
    }
  }

  void _handlePanStart(DragStartDetails details) {
    _dragAccumulated = Offset.zero;
    widget.onStartDrag?.call();
  }

  void _handlePanUpdate(DragUpdateDetails details) {
    _dragAccumulated += details.delta;
    widget.onDragDelta?.call(details.delta);
  }

  void _handlePanEnd(DragEndDetails details) {
    final screenWidth = MediaQuery.maybeSizeOf(context)?.width ?? 1440.0;
    final snapX = _dragAccumulated.dx >= 0 ? screenWidth : 0.0;
    widget.onSnapToEdge?.call(Offset(snapX, _dragAccumulated.dy));
    _dragAccumulated = Offset.zero;
  }

  @override
  Widget build(BuildContext context) {
    final animDuration = UiMotion.effectiveDuration(
      context,
      const Duration(milliseconds: 160),
    );
    final personaState = CompanionMascotWidget.mapPersonaState(
      widget.stateName,
    );
    final voiceActive = CompanionMascotWidget.isVoiceActiveState(
      widget.stateName,
    );
    final showToolBadge =
        widget.stateName == 'acting' &&
        (widget.activeToolLabel?.trim().isNotEmpty ?? false);
    final boxSize = _promptExpanded
        ? kCompanionMascotExpandedSize
        : kCompanionMascotSize;

    return MouseRegion(
      key: const ValueKey('companion-mascot-hover-region'),
      onEnter: (_) => setState(() => _hovered = true),
      onExit: (_) => setState(() => _hovered = false),
      child: GestureDetector(
        key: const ValueKey('companion-mascot-root'),
        behavior: HitTestBehavior.translucent,
        onSecondaryTapDown: (d) => _showContextMenu(d.globalPosition),
        child: FittedBox(
          fit: BoxFit.scaleDown,
          alignment: Alignment.bottomCenter,
          child: SizedBox(
            width: boxSize.width,
            height: boxSize.height,
            child: Column(
              mainAxisAlignment: MainAxisAlignment.end,
              children: [
                if (showToolBadge)
                  Padding(
                    padding: const EdgeInsets.only(bottom: 4),
                    child: _ToolActivityBadge(label: widget.activeToolLabel!),
                  ),
                Expanded(
                  child: GestureDetector(
                    key: const ValueKey('companion-mascot-drag-handle'),
                    behavior: HitTestBehavior.translucent,
                    onPanStart: _handlePanStart,
                    onPanUpdate: _handlePanUpdate,
                    onPanEnd: _handlePanEnd,
                    child: Center(
                      child: Semantics(
                        label:
                            '${CompanionMascotWidget.displayNameFor(widget.mascotId)} Companion (${widget.stateName})',
                        child: GestureDetector(
                          key: const ValueKey('ino-companion-orb-button'),
                          onTap: widget.onOpenChat,
                          child: AnimatedScale(
                            duration: animDuration,
                            scale: widget.stateName == 'happy'
                                ? 1.06
                                : widget.stateName == 'sleeping'
                                ? 0.92
                                : 1.0,
                            child: Opacity(
                              opacity: widget.stateName == 'sleeping'
                                  ? 0.78
                                  : 1.0,
                              child: InoOrbV2(
                                mascot: MascotId.fromId(widget.mascotId),
                                personaState: personaState,
                                audioLevel: widget.audioLevel,
                                size: 88,
                              ),
                            ),
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
                const SizedBox(height: 6),
                AnimatedOpacity(
                  key: const ValueKey('companion-pill-opacity'),
                  duration: animDuration,
                  opacity: _pillOpacity,
                  child: _promptExpanded
                      ? _InlinePromptBar(
                          controller: _promptController,
                          focusNode: _promptFocus,
                          mascotName: CompanionMascotWidget.displayNameFor(
                            widget.mascotId,
                          ),
                          onSubmit: _submitPrompt,
                          onCancel: _collapsePrompt,
                        )
                      : _CompanionActionPill(
                          voiceActive: voiceActive,
                          audioLevel: widget.audioLevel,
                          onOpenPrompt: _expandPrompt,
                          onStartVoice: widget.onStartVoice,
                        ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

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
