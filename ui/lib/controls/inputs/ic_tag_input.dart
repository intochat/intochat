import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/inputs/ic_editable_text.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_form_field.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcTagInput extends StatefulWidget {
  const IcTagInput({
    super.key,
    this.label,
    this.helper,
    this.error,
    this.semanticsId,
    this.tags = const [],
    this.placeholder = 'Add tag...',
    this.onChanged,
  });

  final String? label;
  final String? helper;
  final String? error;
  final String? semanticsId;
  final List<String> tags;
  final String placeholder;
  final ValueChanged<List<String>>? onChanged;

  @override
  State<IcTagInput> createState() => _IcTagInputState();
}

final class _IcTagInputState extends State<IcTagInput> {
  final _controller = TextEditingController();
  final _focus = FocusNode();
  bool _focused = false;

  @override
  void initState() {
    super.initState();
    _focus.addListener(() {
      if (mounted) setState(() => _focused = _focus.hasFocus);
    });
  }

  @override
  void dispose() {
    _controller.dispose();
    _focus.dispose();
    super.dispose();
  }

  void _add(String raw) {
    final clean = raw.trim();
    _controller.clear();
    if (clean.isEmpty || widget.tags.contains(clean)) return;
    widget.onChanged?.call([...widget.tags, clean]);
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final effectiveLabel = (widget.label != null && widget.label!.isNotEmpty)
        ? widget.label!
        : widget.placeholder;

    return IcFormField(
      label: widget.label,
      helper: widget.helper,
      error: widget.error,
      child: GestureDetector(
        onTap: _focus.requestFocus,
        child: AnimatedContainer(
          duration: t.motion.micro,
          padding: EdgeInsets.symmetric(horizontal: t.space.p10, vertical: 5),
          decoration: BoxDecoration(
            color: t.colors.surface,
            borderRadius: BorderRadius.circular(t.radii.input),
            border: Border.all(
              color: _focused ? t.colors.accent : t.colors.borderStrong,
              width: _focused ? 1.5 : 1.0,
            ),
            boxShadow: _focused ? t.focusRing : const [],
          ),
          child: Wrap(
            spacing: t.space.p6,
            runSpacing: t.space.p6,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              for (final tag in widget.tags)
                Container(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 8,
                    vertical: 3,
                  ),
                  decoration: BoxDecoration(
                    color: t.colors.accentSoft,
                    borderRadius: BorderRadius.circular(t.radii.sm),
                  ),
                  child: Row(
                    mainAxisSize: MainAxisSize.min,
                    spacing: 4,
                    children: [
                      Text(
                        tag,
                        style: t.type.codeInline.copyWith(
                          fontSize: 11,
                          color: t.colors.accent,
                        ),
                      ),
                      NakedButton(
                        semanticLabel: 'Remove tag $tag',
                        onPressed: widget.onChanged != null
                            ? () => widget.onChanged!(
                                widget.tags.where((e) => e != tag).toList(),
                              )
                            : null,
                        builder: (_, state, _) => IcIcon(
                          name: 'x',
                          size: 11,
                          color: state.isHovered
                              ? t.colors.accentHover
                              : t.colors.accent,
                        ),
                      ),
                    ],
                  ),
                ),
              ConstrainedBox(
                constraints: const BoxConstraints(minWidth: 96, maxWidth: 180),
                child: Semantics(
                  container: true,
                  identifier: widget.semanticsId,
                  textField: true,
                  label: effectiveLabel,
                  child: Stack(
                    alignment: Alignment.centerLeft,
                    children: [
                      ValueListenableBuilder<TextEditingValue>(
                        valueListenable: _controller,
                        builder: (_, val, _) => val.text.isEmpty
                            ? ExcludeSemantics(
                                child: IgnorePointer(
                                  child: Text(
                                    widget.placeholder,
                                    style: t.type.body.copyWith(
                                      color: t.colors.inkSubtle,
                                    ),
                                  ),
                                ),
                              )
                            : const SizedBox.shrink(),
                      ),
                      IcEditableText(
                        controller: _controller,
                        focusNode: _focus,
                        style: t.type.body,
                        cursorColor: t.colors.accent,
                        backgroundCursorColor: t.colors.border,
                        selectionColor: t.colors.accentSoft,
                        onSubmitted: _add,
                      ),
                    ],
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
