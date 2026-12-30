import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

/// Material-free desktop-grade text input primitive built on Flutter's official
/// [TextSelectionGestureDetectorBuilder] + [EditableText].
///
/// Provides native click-to-place-caret, drag-to-select, Shift+Click extend,
/// double-click word selection, triple-click select-all, and I-beam cursor.
final class IcEditableText extends StatefulWidget {
  const IcEditableText({
    super.key,
    required this.controller,
    required this.focusNode,
    required this.style,
    required this.cursorColor,
    required this.backgroundCursorColor,
    required this.selectionColor,
    this.autofocus = false,
    this.readOnly = false,
    this.enabled = true,
    this.obscureText = false,
    this.maxLines = 1,
    this.minLines = 1,
    this.inputFormatters,
    this.keyboardType = TextInputType.text,
    this.textInputAction,
    this.onChanged,
    this.onSubmitted,
  });

  final TextEditingController controller;
  final FocusNode focusNode;
  final TextStyle style;
  final Color cursorColor;
  final Color backgroundCursorColor;
  final Color selectionColor;
  final bool autofocus;
  final bool readOnly;
  final bool enabled;
  final bool obscureText;
  final int? maxLines;
  final int? minLines;
  final List<TextInputFormatter>? inputFormatters;
  final TextInputType keyboardType;
  final TextInputAction? textInputAction;
  final ValueChanged<String>? onChanged;
  final ValueChanged<String>? onSubmitted;

  @override
  State<IcEditableText> createState() => _IcEditableTextState();
}

final class _IcEditableTextState extends State<IcEditableText>
    implements TextSelectionGestureDetectorBuilderDelegate {
  @override
  final GlobalKey<EditableTextState> editableTextKey =
      GlobalKey<EditableTextState>();

  @override
  bool get forcePressEnabled => false;

  @override
  bool get selectionEnabled => widget.enabled;

  late final TextSelectionGestureDetectorBuilder _gestureDetectorBuilder =
      TextSelectionGestureDetectorBuilder(delegate: this);

  @override
  Widget build(BuildContext context) {
    final interactive = widget.enabled;
    return MouseRegion(
      cursor: interactive ? SystemMouseCursors.text : SystemMouseCursors.basic,
      child: _gestureDetectorBuilder.buildGestureDetector(
        behavior: HitTestBehavior.translucent,
        child: EditableText(
          key: editableTextKey,
          controller: widget.controller,
          focusNode: widget.focusNode,
          autofocus: widget.autofocus,
          readOnly: widget.readOnly || !widget.enabled,
          obscureText: widget.obscureText,
          maxLines: widget.maxLines,
          minLines: widget.minLines,
          inputFormatters: widget.inputFormatters,
          keyboardType: widget.keyboardType,
          style: widget.style,
          cursorColor: widget.cursorColor,
          backgroundCursorColor: widget.backgroundCursorColor,
          selectionColor: widget.selectionColor,
          enableInteractiveSelection: interactive,
          rendererIgnoresPointer: true,
          onChanged: widget.onChanged,
          onSubmitted: widget.onSubmitted,
          textInputAction: widget.textInputAction,
        ),
      ),
    );
  }
}
