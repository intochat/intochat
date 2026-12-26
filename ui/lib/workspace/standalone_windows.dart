import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../host/desktop_window_bridge.dart';
import '../src/chat/patterns/patterns.dart';
import '../src/theme/colors/ui_colors.dart';
import '../src/theme/mix/ui_theme.dart';

/// Dedicated floating Command Palette / Console window (`--into-window-kind=console`).
class StandaloneConsoleWindow extends StatefulWidget {
  const StandaloneConsoleWindow({
    super.key,
    required this.onSubmit,
    required this.onDismiss,
  });

  final ValueChanged<String> onSubmit;
  final VoidCallback onDismiss;

  @override
  State<StandaloneConsoleWindow> createState() =>
      _StandaloneConsoleWindowState();
}

class _StandaloneConsoleWindowState extends State<StandaloneConsoleWindow> {
  final _controller = TextEditingController();

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  void _handleSubmit() {
    final text = _controller.text.trim();
    if (text.isEmpty) return;
    widget.onSubmit(text);
    _controller.clear();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Scaffold(
      backgroundColor: c.surface,
      body: SafeArea(
        child: Padding(
          padding: const EdgeInsets.all(14),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Row(
                children: [
                  const UiInoTile(size: 24),
                  const SizedBox(width: 10),
                  Expanded(
                    child: Text(
                      'IntoChat Console',
                      style: UiType.textStyle(
                        13.5,
                        weight: FontWeight.w600,
                        color: c.textStrong,
                      ),
                    ),
                  ),
                  IconButton(
                    icon: Icon(LucideIcons.x, size: 16, color: c.textMuted),
                    onPressed: widget.onDismiss,
                    tooltip: 'Close',
                  ),
                ],
              ),
              const SizedBox(height: 10),
              TextField(
                controller: _controller,
                autofocus: true,
                onSubmitted: (_) => _handleSubmit(),
                decoration: InputDecoration(
                  hintText: 'Ask Ino or run a command…',
                  prefixIcon: Icon(
                    LucideIcons.terminal,
                    size: 16,
                    color: c.accent,
                  ),
                  filled: true,
                  fillColor: c.surface,
                  border: OutlineInputBorder(
                    borderRadius: BorderRadius.circular(10),
                    borderSide: BorderSide(
                      color: c.textMuted.withValues(alpha: 0.25),
                    ),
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

/// Compact 148x164 Floating Companion Mascot window (`--into-window-kind=orb`)
/// designed for zero layout overflow.
class FloatingCompanionWindow extends StatelessWidget {
  const FloatingCompanionWindow({
    super.key,
    this.bridge = const DesktopWindowBridge(),
    this.onTap,
  });

  final DesktopWindowBridge bridge;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Scaffold(
      backgroundColor: Colors.transparent,
      body: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 140, maxHeight: 156),
          child: InkWell(
            borderRadius: BorderRadius.circular(24),
            onTap:
                onTap ??
                () => bridge.focusWindow('chat'),
            child: Container(
              padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 10),
              decoration: BoxDecoration(
                color: c.surface,
                borderRadius: BorderRadius.circular(24),
                border: Border.all(color: c.textMuted.withValues(alpha: 0.25)),
              ),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                mainAxisAlignment: MainAxisAlignment.center,
                children: [
                  const UiInoTile(size: 56),
                  const SizedBox(height: 8),
                  Text(
                    'Ino',
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      13,
                      weight: FontWeight.w600,
                      color: c.textStrong,
                    ),
                  ),
                  Text(
                    'Ready',
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(11, color: c.textMuted),
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }
}
