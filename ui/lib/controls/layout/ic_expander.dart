import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_heading.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcExpander extends StatefulWidget {
  const IcExpander({
    super.key,
    required this.title,
    required this.content,
    this.expanded = false,
    this.subtitle,
    this.icon,
    this.trailing,
    this.onToggle,
  });

  final String title;
  final Widget content;
  final bool expanded;
  final String? subtitle;
  final String? icon;
  final Widget? trailing;
  final VoidCallback? onToggle;

  @override
  State<IcExpander> createState() => _IcExpanderState();
}

final class _IcExpanderState extends State<IcExpander> {
  late bool _expanded = widget.expanded;

  @override
  void didUpdateWidget(IcExpander old) {
    super.didUpdateWidget(old);
    if (old.expanded != widget.expanded) _expanded = widget.expanded;
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      decoration: BoxDecoration(
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.cardV81),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Semantics(
            expanded: _expanded,
            child: NakedButton(
              onPressed: () {
                setState(() => _expanded = !_expanded);
                widget.onToggle?.call();
              },
              builder: (_, state, _) => AnimatedContainer(
                duration: t.motion.micro,
                padding: EdgeInsets.symmetric(
                  horizontal: t.space.p16,
                  vertical: t.space.p14,
                ),
                decoration: BoxDecoration(
                  color: state.isHovered
                      ? t.colors.overlayHover
                      : const Color(0x00000000),
                  borderRadius: BorderRadius.circular(t.radii.card),
                  boxShadow: state.isFocused ? t.focusRing : const [],
                ),
                child: Row(
                  spacing: t.space.p12,
                  children: [
                    if (widget.icon != null && widget.icon!.isNotEmpty)
                      Container(
                        width: 32,
                        height: 32,
                        alignment: Alignment.center,
                        decoration: BoxDecoration(
                          color: t.colors.recessed,
                          borderRadius: BorderRadius.circular(t.radii.md),
                          border: Border.all(color: t.colors.border),
                        ),
                        child: IcIcon(
                          name: widget.icon!,
                          size: 16,
                          color: t.colors.inkMuted,
                        ),
                      ),
                    Expanded(
                      child: Column(
                        mainAxisSize: MainAxisSize.min,
                        crossAxisAlignment: CrossAxisAlignment.start,
                        spacing: 2,
                        children: [
                          IcHeading(
                            text: widget.title,
                            level: 3,
                            style: t.type.bodyStrong,
                          ),
                          if (widget.subtitle != null &&
                              widget.subtitle!.isNotEmpty)
                            Text(widget.subtitle!, style: t.type.caption),
                        ],
                      ),
                    ),
                    ?widget.trailing,
                    AnimatedRotation(
                      turns: _expanded ? 0.25 : 0.0,
                      duration: t.motion.expander,
                      curve: t.motion.expanderCurve,
                      child: IcIcon(
                        name: 'caret-right',
                        size: 15,
                        color: t.colors.ink,
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ),
          if (_expanded) ...[
            Container(height: 1, color: t.colors.border),
            Padding(
              padding: EdgeInsets.fromLTRB(
                t.space.p16,
                t.space.p12,
                t.space.p16,
                t.space.p14,
              ),
              child: widget.content,
            ),
          ],
        ],
      ),
    );
  }
}
