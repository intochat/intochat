import 'dart:math' as math;

import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_text_box.dart';

final class IcSettingRow extends StatelessWidget {
  const IcSettingRow({
    super.key,
    required this.title,
    required this.control,
    this.description,
    this.icon,
  });

  final String title;
  final Widget control;
  final String? description;
  final String? icon;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return LayoutBuilder(
      builder: (_, constraints) {
        final maxW = constraints.maxWidth.isFinite
            ? constraints.maxWidth
            : 720.0;
        final controlMaxW = math.max(120.0, math.min(300.0, maxW * 0.45));
        final textBlock = Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          spacing: 2,
          children: [
            Text(title, style: t.type.controlLabel),
            if (description != null && description!.isNotEmpty)
              Text(description!, style: t.type.caption),
          ],
        );

        return Container(
          padding: EdgeInsets.symmetric(vertical: t.space.p10),
          decoration: BoxDecoration(
            border: Border(bottom: BorderSide(color: t.colors.border)),
          ),
          child: maxW < 420
              ? Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.start,
                  spacing: t.space.p8,
                  children: [
                    Row(
                      spacing: t.space.p8,
                      children: [
                        if (icon != null && icon!.isNotEmpty)
                          IcIcon(
                            name: icon!,
                            size: 16,
                            color: t.colors.inkMuted,
                          ),
                        Expanded(child: textBlock),
                      ],
                    ),
                    ConstrainedBox(
                      constraints: BoxConstraints(maxWidth: maxW),
                      child: control,
                    ),
                  ],
                )
              : Row(
                  crossAxisAlignment: CrossAxisAlignment.center,
                  spacing: t.space.p14,
                  children: [
                    if (icon != null && icon!.isNotEmpty)
                      IcIcon(name: icon!, size: 16, color: t.colors.inkMuted),
                    Expanded(child: textBlock),
                    ConstrainedBox(
                      constraints: BoxConstraints(maxWidth: controlMaxW),
                      child: control,
                    ),
                  ],
                ),
        );
      },
    );
  }
}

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
      spacing: t.space.p8,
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
          IcButton(
            label: 'Cancel',
            tone: IcButtonTone.ghost,
            size: IcControlSize.sm,
            onPressed: widget.enabled ? _cancel : null,
          ),
          IcButton(
            label: 'Save',
            tone: IcButtonTone.primary,
            size: IcControlSize.sm,
            onPressed: widget.enabled ? _save : null,
          ),
        ] else if (_saved)
          Padding(
            padding: const EdgeInsets.only(bottom: 8),
            child: Text(
              'Saved',
              style: t.type.caption.copyWith(color: t.colors.done),
            ),
          ),
      ],
    );
  }
}

final class IcBanner extends StatelessWidget {
  const IcBanner({
    super.key,
    required this.message,
    this.title,
    this.tone = IcStatusTone.accent,
    this.action,
  });

  final String message;
  final String? title;
  final IcStatusTone tone;
  final Widget? action;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final (bg, fg, border) = t.colors.toneColors(tone);
    final iconName = switch (tone) {
      IcStatusTone.fault => 'triangle-alert',
      IcStatusTone.thinking => 'hand',
      IcStatusTone.done => 'check',
      _ => 'info',
    };
    return Container(
      padding: EdgeInsets.all(t.space.p12),
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: border),
      ),
      child: Row(
        spacing: t.space.p10,
        children: [
          IcIcon(name: iconName, size: 16, color: fg),
          Expanded(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              spacing: 2,
              children: [
                if (title != null && title!.isNotEmpty)
                  Text(title!, style: t.type.controlLabel.copyWith(color: fg)),
                Text(
                  message,
                  style: t.type.bodyMuted.copyWith(color: t.colors.ink),
                ),
              ],
            ),
          ),
          ?action,
        ],
      ),
    );
  }
}

final class IcKeyCap extends StatelessWidget {
  const IcKeyCap({super.key, required this.label, this.keys});
  final String label;
  final List<String>? keys;

  Widget _cap(IcThemeData t, String text) => Container(
    padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 2),
    decoration: BoxDecoration(
      color: t.colors.recessed,
      borderRadius: BorderRadius.circular(t.radii.keyCap),
      border: Border.all(color: t.colors.borderStrong),
    ),
    child: Text(text, style: t.type.keyCap.copyWith(color: t.colors.ink)),
  );

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final chord = keys;
    if (chord == null || chord.isEmpty) {
      return _cap(t, label);
    }
    return Row(
      mainAxisSize: MainAxisSize.min,
      spacing: 4,
      children: [
        for (var i = 0; i < chord.length; i++) ...[
          if (i > 0)
            Text('+', style: t.type.caption.copyWith(color: t.colors.inkMuted)),
          _cap(t, chord[i]),
        ],
      ],
    );
  }
}
