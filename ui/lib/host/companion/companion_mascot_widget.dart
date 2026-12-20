import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../../src/widgets/ino/living_mascot.dart';

part 'companion_mascot_widgets.dart';

const Size kCompanionMascotSize = Size(148, 164);

const Size kCompanionMascotExpandedSize = Size(340, 176);

const List<String> kCompanionMascotIds = <String>[
  'ino',
  'sizzy',
  'yasya',
  'vex',
  'ember',
  'mochi',
  'nyx',
  'pip',
  'bramble',
  'kumo',
];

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

  static String displayNameFor(String mascotId) =>
      MascotPersonas.of(MascotId.fromId(mascotId)).displayName;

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
      color: const Color(0xF21E1E22),
      elevation: 8,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(12),
        side: const BorderSide(color: Color(0x28FFFFFF)),
      ),
      position: RelativeRect.fromLTRB(
        globalPosition.dx,
        globalPosition.dy,
        globalPosition.dx + 1,
        globalPosition.dy + 1,
      ),
      items: const <PopupMenuEntry<String>>[
        PopupMenuItem<String>(
          value: 'settings',
          height: 36,
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(LucideIcons.settings, size: 15, color: Colors.white),
              SizedBox(width: 8),
              Text(
                'Settings',
                style: TextStyle(color: Colors.white, fontSize: 13),
              ),
            ],
          ),
        ),
        PopupMenuItem<String>(
          value: 'hide',
          height: 36,
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(LucideIcons.eyeOff, size: 15, color: Colors.white),
              SizedBox(width: 8),
              Text(
                'Hide Mini',
                style: TextStyle(color: Colors.white, fontSize: 13),
              ),
            ],
          ),
        ),
      ],
    );
    if (!mounted || selected == null) return;
    switch (selected) {
      case 'settings':
        widget.onOpenSettings?.call();
      case 'hide':
        widget.onHideToTray?.call();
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
                              child: LivingMascot(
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
