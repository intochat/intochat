import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcPinInput extends StatefulWidget {
  const IcPinInput({
    super.key,
    this.length = 6,
    this.value = '',
    this.helper,
    this.error,
    this.masked = false,
    this.onSubmitted,
  });

  final int length;
  final String value;
  final String? helper;
  final String? error;
  final bool masked;
  final ValueChanged<String>? onSubmitted;

  @override
  State<IcPinInput> createState() => _IcPinInputState();
}

final class _IcPinInputState extends State<IcPinInput> {
  late final _controller = TextEditingController(text: widget.value);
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
  void didUpdateWidget(IcPinInput old) {
    super.didUpdateWidget(old);
    if (old.value != widget.value && _controller.text != widget.value) {
      _controller.text = widget.value;
    }
  }

  @override
  void dispose() {
    _controller.dispose();
    _focus.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final hasError = widget.error != null && widget.error!.isNotEmpty;
    final text = _controller.text;

    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.start,
      spacing: t.space.p6,
      children: [
        GestureDetector(
          onTap: _focus.requestFocus,
          child: Stack(
            children: [
              SizedBox(
                width: 1,
                height: 1,
                child: EditableText(
                  controller: _controller,
                  focusNode: _focus,
                  keyboardType: TextInputType.number,
                  inputFormatters: [
                    LengthLimitingTextInputFormatter(widget.length),
                  ],
                  style: t.type.codeInline,
                  cursorColor: t.colors.accent,
                  backgroundCursorColor: t.colors.border,
                  onChanged: (v) {
                    setState(() {});
                    if (v.length >= widget.length) widget.onSubmitted?.call(v);
                  },
                  onSubmitted: widget.onSubmitted,
                ),
              ),
              Wrap(
                spacing: t.space.p8,
                runSpacing: t.space.p6,
                crossAxisAlignment: WrapCrossAlignment.center,
                children: [
                  for (var i = 0; i < widget.length; i++)
                    Builder(
                      builder: (_) {
                        final isFilled = i < text.length;
                        final isActive =
                            _focused &&
                            (i == text.length ||
                                (text.length == widget.length &&
                                    i == widget.length - 1));
                        final fillColor = isFilled && !isActive
                            ? t.colors.recessed
                            : t.colors.surface;
                        final borderColor = hasError
                            ? t.colors.fault
                            : isActive
                            ? t.colors.accent
                            : isFilled
                            ? t.colors.borderStrong
                            : t.colors.border;
                        return AnimatedContainer(
                          duration: t.motion.micro,
                          width: 34,
                          height: 36,
                          alignment: Alignment.center,
                          decoration: BoxDecoration(
                            color: fillColor,
                            borderRadius: BorderRadius.circular(t.radii.md),
                            border: Border.all(
                              color: borderColor,
                              width: isActive ? 2.0 : 1.0,
                            ),
                            boxShadow: isActive ? t.focusRing : const [],
                          ),
                          child: isFilled
                              ? Text(
                                  widget.masked ? '•' : text[i],
                                  style: t.type.codeBlock.copyWith(
                                    fontSize: 15,
                                    fontWeight: FontWeight.w600,
                                    color: t.colors.ink,
                                  ),
                                )
                              : isActive
                              ? Text(
                                  '|',
                                  style: t.type.codeBlock.copyWith(
                                    fontSize: 15,
                                    fontWeight: FontWeight.w600,
                                    color: t.colors.accent,
                                  ),
                                )
                              : null,
                        );
                      },
                    ),
                  if (!hasError &&
                      widget.helper != null &&
                      widget.helper!.isNotEmpty)
                    Text(
                      widget.helper!,
                      style: t.type.codeInline.copyWith(
                        fontSize: 11,
                        color: t.colors.inkMuted,
                      ),
                    ),
                ],
              ),
            ],
          ),
        ),
        if (hasError)
          Text(
            widget.error!,
            style: t.type.caption.copyWith(color: t.colors.fault),
          ),
      ],
    );
  }
}
