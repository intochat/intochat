import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_live_status.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_text_box.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcInlineSave extends StatefulWidget {
  const IcInlineSave({
    super.key,
    required this.label,
    required this.value,
    this.placeholder,
    this.enabled = true,
    this.semanticsId,
    this.onSave,
  });

  final String label;
  final String value;
  final String? placeholder;
  final bool enabled;
  final String? semanticsId;
  final ValueChanged<String>? onSave;

  @override
  State<IcInlineSave> createState() => _IcInlineSaveState();
}

final class _IcInlineSaveState extends State<IcInlineSave> {
  late final TextEditingController _controller = TextEditingController(
    text: widget.value,
  );
  bool _dirty = false;
  bool _saved = false;

  @override
  void didUpdateWidget(covariant IcInlineSave old) {
    super.didUpdateWidget(old);
    if (old.value != widget.value && _controller.text != widget.value) {
      _controller.text = widget.value;
      _dirty = false;
    }
  }

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  void _save() {
    widget.onSave?.call(_controller.text.trim());
    setState(() {
      _dirty = false;
      _saved = true;
    });
  }

  void _cancel() {
    _controller.text = widget.value;
    setState(() {
      _dirty = false;
      _saved = false;
    });
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Row(
      crossAxisAlignment: CrossAxisAlignment.end,
      children: [
        Expanded(
          child: IcTextBox(
            semanticsId: widget.semanticsId,
            label: widget.label,
            controller: _controller,
            placeholder: widget.placeholder,
            enabled: widget.enabled,
            onChanged: (v) => setState(() {
              _dirty = v.trim() != widget.value.trim();
              _saved = false;
            }),
            onSubmitted: (_) => _save(),
          ),
        ),
        if (_dirty) ...[
          SizedBox(width: t.space.p8),
          IcButton(
            label: 'Save',
            tone: IcButtonTone.primary,
            size: IcControlSize.sm,
            onPressed: widget.enabled ? _save : null,
          ),
          SizedBox(width: t.space.p8),
          IcButton(
            label: 'Cancel',
            tone: IcButtonTone.ghost,
            size: IcControlSize.sm,
            onPressed: widget.enabled ? _cancel : null,
          ),
        ],
        IcLiveStatus(
          child: !_dirty && _saved
              ? Padding(
                  padding: EdgeInsets.only(left: t.space.p8, bottom: 8),
                  child: Text(
                    'Saved',
                    style: t.type.caption.copyWith(color: t.colors.done),
                  ),
                )
              : const SizedBox.shrink(),
        ),
      ],
    );
  }
}
