import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import 'package:intochat_os_flutter_shell/src/primitives/core/focus_stops.dart';
import 'package:intochat_os_flutter_shell/src/theme/colors/ui_colors.dart';
import 'package:intochat_os_flutter_shell/src/theme/mix/ui_theme.dart';
import 'package:intochat_os_flutter_shell/src/theme/tokens/ui_tokens.dart';

export 'package:intochat_os_flutter_shell/src/primitives/core/focus_stops.dart';

class PromptScope extends InheritedWidget {
  const PromptScope({
    super.key,
    required super.child,
    this.onChat,
    this.docked = false,
    this.suppressDefault = false,
  });

  final VoidCallback? onChat;
  final bool docked;
  final bool suppressDefault;

  static PromptScope? maybeOf(BuildContext context) =>
      context.dependOnInheritedWidgetOfExactType<PromptScope>();

  @override
  bool updateShouldNotify(PromptScope old) =>
      old.onChat != onChat ||
      old.docked != docked ||
      old.suppressDefault != suppressDefault;
}

class PromptOption {
  const PromptOption(
    this.label, {
    this.onTap,
    this.detail,
    this.icon,
    this.danger = false,
  });

  final String label;
  final String? detail;
  final IconData? icon;
  final VoidCallback? onTap;
  final bool danger;
}

class PromptOptions extends StatelessWidget {
  const PromptOptions({super.key, required this.options, this.note});

  final List<PromptOption> options;
  final String? note;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final scope = PromptScope.maybeOf(context);
    final group = PromptKeys.maybeOf(context);
    final firstLive = (scope?.suppressDefault ?? false)
        ? -1
        : options.indexWhere((o) => o.onTap != null);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      mainAxisSize: MainAxisSize.min,
      children: [
        for (final (i, o) in options.indexed) ...[
          if (i > 0) const SizedBox(height: 6),
          _OptionRow(option: o, number: i + 1, isDefault: i == firstLive),
        ],
        const SizedBox(height: 6),
        _OptionRow(
          option: PromptOption(
            'Chat about this',
            icon: LucideIcons.messageSquare,
            detail: 'Ask or tell Ino something first',
            onTap: scope?.onChat ?? () {},
          ),
          number: options.length + 1,
          chat: true,
        ),
        if (note != null || (group?.focused ?? false)) ...[
          const SizedBox(height: 10),
          Row(
            children: [
              if (note != null)
                Expanded(
                  child: Text(
                    note!,
                    style: UiType.textStyle(12, color: c.textMuted),
                  ),
                )
              else
                const Spacer(),
              if (group?.focused ?? false)
                Text(
                  '↑↓ to move  ·  ↵ to choose  ·  Esc to chat',
                  style: UiType.textStyle(12, color: c.textSubtle),
                ),
            ],
          ),
        ],
      ],
    );
  }
}

class _OptionRow extends StatefulWidget {
  const _OptionRow({
    required this.option,
    required this.number,
    this.isDefault = false,
    this.chat = false,
  });

  final PromptOption option;
  final int number;
  final bool isDefault;
  final bool chat;

  @override
  State<_OptionRow> createState() => _OptionRowState();
}

class _OptionRowState extends State<_OptionRow> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final o = widget.option;
    final disabled = o.onTap == null;
    return Stop(
      onActivate: o.onTap,
      number: disabled ? null : widget.number,
      isDefault: widget.isDefault,
      chat: widget.chat,
      builder: (context, v) {
        final on = v.selected;
        final labelColor = o.danger
            ? c.error
            : (widget.chat ? c.textBody : c.textStrong);
        return Opacity(
          opacity: disabled ? 0.45 : 1,
          child: MouseRegion(
            cursor: disabled ? MouseCursor.defer : SystemMouseCursors.click,
            onEnter: (_) => setState(() => _hover = true),
            onExit: (_) => setState(() => _hover = false),
            child: GestureDetector(
              onTap: o.onTap,
              child: AnimatedContainer(
                duration: UiTokens.of(context).fast,
                constraints: const BoxConstraints(minHeight: 42),
                padding: EdgeInsets.symmetric(
                  horizontal: on ? 11.5 : 12,
                  vertical: on ? 7.5 : 8,
                ),
                decoration: BoxDecoration(
                  color: on
                      ? c.accentTint
                      : (_hover && !disabled ? c.surfaceSunk : c.surfaceCard),
                  borderRadius: BorderRadius.circular(
                    UiTokens.of(context).button,
                  ),
                  border: Border.all(
                    color: on ? c.accent : c.borderInput,
                    width: on ? 1.5 : 1,
                  ),
                ),
                child: Row(
                  children: [
                    Container(
                      width: 22,
                      height: 22,
                      alignment: Alignment.center,
                      decoration: BoxDecoration(
                        color: on ? c.accent : c.surfaceSunk,
                        borderRadius: BorderRadius.circular(
                          UiTokens.of(context).xs,
                        ),
                      ),
                      child: Text(
                        '${widget.number}',
                        style: UiType.textStyle(
                          12,
                          weight: FontWeight.w700,
                          color: on ? c.onAccent : c.textBody,
                          tnum: true,
                        ),
                      ),
                    ),
                    const SizedBox(width: 12),
                    if (o.icon != null) ...[
                      Icon(
                        o.icon,
                        size: 15,
                        color: widget.chat ? c.textMuted : labelColor,
                      ),
                      const SizedBox(width: 8),
                    ],
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          Text(
                            o.label,
                            style: UiType.textStyle(
                              14,
                              weight: widget.chat
                                  ? FontWeight.w500
                                  : FontWeight.w600,
                              color: labelColor,
                            ),
                          ),
                          if (o.detail != null)
                            Padding(
                              padding: const EdgeInsets.only(top: 1),
                              child: Text(
                                o.detail!,
                                style: UiType.textStyle(12, color: c.textMuted),
                              ),
                            ),
                        ],
                      ),
                    ),
                    const SizedBox(width: 8),
                    if (on)
                      Text(
                        '↵',
                        style: UiType.textStyle(
                          13,
                          weight: FontWeight.w600,
                          color: c.accent,
                        ),
                      )
                    else
                      Icon(
                        LucideIcons.chevronRight,
                        size: 15,
                        color: c.textSubtle,
                      ),
                  ],
                ),
              ),
            ),
          ),
        );
      },
    );
  }
}
