import 'dart:math' as math;

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_select.dart';

final class IcPinInput extends StatefulWidget {
  const IcPinInput({super.key, this.length = 6, this.value = '', this.helper, this.error, this.masked = false, this.onSubmitted});
  final int length;
  final String value;
  final String? helper, error;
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
    _focus.addListener(() { if (mounted) setState(() => _focused = _focus.hasFocus); });
  }

  @override
  void didUpdateWidget(IcPinInput old) {
    super.didUpdateWidget(old);
    if (old.value != widget.value && _controller.text != widget.value) _controller.text = widget.value;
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
                  inputFormatters: [LengthLimitingTextInputFormatter(widget.length)],
                  style: t.type.codeInline,
                  cursorColor: t.colors.accent,
                  backgroundCursorColor: t.colors.border,
                  onChanged: (v) { setState(() {}); if (v.length >= widget.length) widget.onSubmitted?.call(v); },
                  onSubmitted: widget.onSubmitted,
                ),
              ),
              Row(
                mainAxisSize: MainAxisSize.min,
                spacing: t.space.p8,
                children: [
                  for (var i = 0; i < widget.length; i++)
                    Builder(builder: (_) {
                      final active = _focused && (i == text.length || (text.length == widget.length && i == widget.length - 1));
                      return AnimatedContainer(
                        duration: t.motion.micro,
                        width: 38,
                        height: 40,
                        alignment: Alignment.center,
                        decoration: BoxDecoration(
                          color: t.colors.surface,
                          borderRadius: BorderRadius.circular(t.radii.input),
                          border: Border.all(
                            color: hasError ? t.colors.fault : active ? t.colors.accent : t.colors.borderStrong,
                            width: active ? 1.5 : 1,
                          ),
                          boxShadow: active ? t.focusRing : const [],
                        ),
                        child: Text(i < text.length ? (widget.masked ? '•' : text[i]) : '', style: t.type.codeInline),
                      );
                    }),
                ],
              ),
            ],
          ),
        ),
        if (hasError) Text(widget.error!, style: t.type.caption.copyWith(color: t.colors.fault))
        else if (widget.helper != null && widget.helper!.isNotEmpty) Text(widget.helper!, style: t.type.caption),
      ],
    );
  }
}

final class IcNumberBox extends StatelessWidget {
  const IcNumberBox({super.key, this.label, required this.value, this.min, this.max, this.step = 1, this.unit, this.onChanged});
  final String? label, unit;
  final num value, step;
  final num? min, max;
  final ValueChanged<num>? onChanged;

  void _bump(num delta) {
    if (onChanged == null) return;
    var next = value + delta;
    if (min != null && next < min!) next = min!;
    if (max != null && next > max!) next = max!;
    onChanged!(next);
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final canDec = onChanged != null && (min == null || value > min!);
    final canInc = onChanged != null && (max == null || value < max!);
    final display = unit != null && unit!.isNotEmpty ? '$value $unit' : '$value';

    Widget btn(String icon, bool enabled, VoidCallback onTap) => NakedButton(
      enabled: enabled,
      onPressed: enabled ? onTap : null,
      builder: (_, state, _) => Container(
        width: 30,
        height: 30,
        alignment: Alignment.center,
        decoration: BoxDecoration(
          color: state.isHovered && enabled ? t.colors.recessed : const Color(0x00000000),
          borderRadius: BorderRadius.circular(t.radii.sm),
        ),
        child: IcIcon(name: icon, size: 13, color: enabled ? t.colors.ink : t.colors.inkSubtle),
      ),
    );

    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.start,
      spacing: t.space.p6,
      children: [
        if (label != null && label!.isNotEmpty) Text(label!, style: t.type.caption.copyWith(color: t.colors.ink)),
        Container(
          height: 32,
          decoration: BoxDecoration(
            color: t.colors.surface,
            borderRadius: BorderRadius.circular(t.radii.input),
            border: Border.all(color: t.colors.border),
          ),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              btn('minus', canDec, () => _bump(-step)),
              Container(width: 1, height: 18, color: t.colors.border),
              Padding(padding: EdgeInsets.symmetric(horizontal: t.space.p12), child: Text(display, style: t.type.codeInline)),
              Container(width: 1, height: 18, color: t.colors.border),
              btn('plus', canInc, () => _bump(step)),
            ],
          ),
        ),
      ],
    );
  }
}

final class IcTagInput extends StatefulWidget {
  const IcTagInput({super.key, this.label, this.tags = const [], this.placeholder = 'Add tag...', this.onChanged});
  final String? label;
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
    _focus.addListener(() { if (mounted) setState(() => _focused = _focus.hasFocus); });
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
    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: t.space.p6,
      children: [
        if (widget.label != null && widget.label!.isNotEmpty)
          Text(widget.label!, style: t.type.caption.copyWith(color: t.colors.ink)),
        GestureDetector(
          onTap: _focus.requestFocus,
          child: AnimatedContainer(
            duration: t.motion.micro,
            padding: EdgeInsets.all(t.space.p6),
            decoration: BoxDecoration(
              color: t.colors.surface,
              borderRadius: BorderRadius.circular(t.radii.input),
              border: Border.all(color: _focused ? t.colors.accent : t.colors.border),
              boxShadow: _focused ? t.focusRing : const [],
            ),
            child: Wrap(
              spacing: t.space.p6,
              runSpacing: t.space.p6,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                for (final tag in widget.tags)
                  Container(
                    padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
                    decoration: BoxDecoration(
                      color: t.colors.accentSoft,
                      borderRadius: BorderRadius.circular(t.radii.pill),
                      border: Border.all(color: t.colors.accent.withValues(alpha: 0.35)),
                    ),
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      spacing: 4,
                      children: [
                        Text(tag, style: t.type.caption.copyWith(color: t.colors.accent)),
                        GestureDetector(
                          onTap: () => widget.onChanged?.call(widget.tags.where((e) => e != tag).toList()),
                          child: IcIcon(name: 'x', size: 11, color: t.colors.accent),
                        ),
                      ],
                    ),
                  ),
                ConstrainedBox(
                  constraints: const BoxConstraints(minWidth: 96, maxWidth: 180),
                  child: Stack(
                    alignment: Alignment.centerLeft,
                    children: [
                      ValueListenableBuilder<TextEditingValue>(
                        valueListenable: _controller,
                        builder: (_, val, _) => val.text.isEmpty
                            ? IgnorePointer(child: Text(widget.placeholder, style: t.type.body.copyWith(color: t.colors.inkSubtle)))
                            : const SizedBox.shrink(),
                      ),
                      EditableText(
                        controller: _controller,
                        focusNode: _focus,
                        style: t.type.body,
                        cursorColor: t.colors.accent,
                        backgroundCursorColor: t.colors.border,
                        onSubmitted: _add,
                      ),
                    ],
                  ),
                ),
              ],
            ),
          ),
        ),
      ],
    );
  }
}

final class IcFileDropZone extends StatelessWidget {
  const IcFileDropZone({super.key, required this.prompt, this.acceptHint, this.browseLabel = 'Browse files', this.onBrowse});
  final String prompt, browseLabel;
  final String? acceptHint;
  final VoidCallback? onBrowse;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return NakedButton(
      onPressed: onBrowse,
      builder: (_, state, _) => AnimatedContainer(
        duration: t.motion.micro,
        padding: EdgeInsets.all(t.space.p16),
        decoration: BoxDecoration(
          color: state.isHovered ? t.colors.surface : t.colors.recessed,
          borderRadius: BorderRadius.circular(t.radii.card),
          border: Border.all(
            color: state.isFocused ? t.colors.accent : state.isHovered ? t.colors.borderStrong : t.colors.border,
          ),
          boxShadow: state.isFocused ? t.focusRing : const [],
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          spacing: t.space.p6,
          children: [
            IcIcon(name: 'upload', size: 18, color: t.colors.inkMuted),
            Text(prompt, style: t.type.body),
            Text(browseLabel, style: t.type.controlLabel.copyWith(color: t.colors.accent)),
            if (acceptHint != null && acceptHint!.isNotEmpty) Text(acceptHint!, style: t.type.caption),
          ],
        ),
      ),
    );
  }
}

final class IcRadioGroup extends StatelessWidget {
  const IcRadioGroup({super.key, this.label, this.selectedId, required this.options, this.horizontal = false, this.onChanged});
  final String? label, selectedId;
  final List<IcSelectOption> options;
  final bool horizontal;
  final ValueChanged<String>? onChanged;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final items = [
      for (final opt in options)
        NakedButton(
          onPressed: onChanged != null ? () => onChanged!(opt.id) : null,
          builder: (_, state, _) {
            final sel = opt.id == selectedId;
            return Row(
              mainAxisSize: MainAxisSize.min,
              spacing: t.space.p8,
              children: [
                AnimatedContainer(
                  duration: t.motion.control,
                  width: 18,
                  height: 18,
                  alignment: Alignment.center,
                  decoration: BoxDecoration(
                    color: t.colors.surface,
                    shape: BoxShape.circle,
                    border: Border.all(color: sel ? t.colors.accent : t.colors.borderStrong, width: sel ? 1.5 : 1),
                    boxShadow: state.isFocused ? t.focusRing : const [],
                  ),
                  child: sel ? Container(width: 8, height: 8, decoration: BoxDecoration(color: t.colors.accent, shape: BoxShape.circle)) : null,
                ),
                Text(opt.label, style: t.type.controlLabel),
              ],
            );
          },
        ),
    ];

    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.start,
      spacing: t.space.p8,
      children: [
        if (label != null && label!.isNotEmpty) Text(label!, style: t.type.caption.copyWith(color: t.colors.ink)),
        horizontal
            ? Wrap(spacing: t.space.p14, runSpacing: t.space.p8, children: items)
            : Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.start, spacing: t.space.p8, children: items),
      ],
    );
  }
}

final class IcSegmentedControl extends StatelessWidget {
  const IcSegmentedControl({super.key, this.selectedId, required this.options, this.onChanged});
  final String? selectedId;
  final List<IcSelectOption> options;
  final ValueChanged<String>? onChanged;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: const EdgeInsets.all(3),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.pill),
        border: Border.all(color: t.colors.border),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        spacing: 2,
        children: [
          for (final opt in options)
            NakedButton(
              onPressed: onChanged != null ? () => onChanged!(opt.id) : null,
              builder: (_, state, _) {
                final sel = opt.id == selectedId;
                return AnimatedContainer(
                  duration: t.motion.control,
                  padding: EdgeInsets.symmetric(horizontal: t.space.p12, vertical: t.space.p6),
                  decoration: BoxDecoration(
                    color: sel ? t.colors.surface : const Color(0x00000000),
                    borderRadius: BorderRadius.circular(t.radii.pill),
                    boxShadow: state.isFocused ? t.focusRing : sel ? t.elevation.md : const [],
                  ),
                  child: Text(opt.label, style: t.type.controlLabel.copyWith(color: sel ? t.colors.ink : t.colors.inkMuted)),
                );
              },
            ),
        ],
      ),
    );
  }
}

final class IcRangeSlider extends StatelessWidget {
  const IcRangeSlider({super.key, this.label, required this.start, required this.end, required this.min, required this.max, this.step = 1, this.prefix, this.unit, this.onChanged});
  final String? label, prefix, unit;
  final double start, end, min, max, step;
  final ValueChanged<(double, double)>? onChanged;

  double _snap(double raw) {
    final c = raw.clamp(min, max);
    return step <= 0 ? c : (min + ((c - min) / step).round() * step).clamp(min, max);
  }

  String _fmt(double v) => '${prefix ?? ''}${v.toStringAsFixed(step < 1 ? 1 : 0)}${unit ?? ''}';

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final span = math.max(0.0001, max - min);
    final fStart = ((start - min) / span).clamp(0.0, 1.0);
    final fEnd = ((end - min) / span).clamp(fStart, 1.0);

    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: t.space.p6,
      children: [
        Row(
          children: [
            if (label != null && label!.isNotEmpty) Expanded(child: Text(label!, style: t.type.caption.copyWith(color: t.colors.ink))),
            Text('${_fmt(start)} – ${_fmt(end)}', style: t.type.codeInline),
          ],
        ),
        LayoutBuilder(
          builder: (_, constraints) {
            final width = math.max(1.0, constraints.maxWidth);
            void updateAt(double dx) {
              if (onChanged == null) return;
              final v = _snap(min + (dx / width).clamp(0.0, 1.0) * span);
              onChanged!((v - start).abs() <= (v - end).abs() ? (math.min(v, end), end) : (start, math.max(v, start)));
            }

            return GestureDetector(
              onTapDown: (d) => updateAt(d.localPosition.dx),
              onHorizontalDragUpdate: (d) => updateAt(d.localPosition.dx),
              child: SizedBox(
                height: 24,
                child: Stack(
                  alignment: Alignment.centerLeft,
                  children: [
                    Container(height: 4, decoration: BoxDecoration(color: t.colors.borderStrong, borderRadius: BorderRadius.circular(t.radii.pill))),
                    Positioned(
                      left: width * fStart,
                      width: math.max(0, width * (fEnd - fStart)),
                      child: Container(height: 4, decoration: BoxDecoration(color: t.colors.accent, borderRadius: BorderRadius.circular(t.radii.pill))),
                    ),
                    for (final f in [fStart, fEnd])
                      Positioned(
                        left: (width - 16) * f,
                        child: Container(
                          width: 16,
                          height: 16,
                          decoration: BoxDecoration(
                            color: t.colors.surface,
                            shape: BoxShape.circle,
                            border: Border.all(color: t.colors.accent, width: 2),
                          ),
                        ),
                      ),
                  ],
                ),
              ),
            );
          },
        ),
      ],
    );
  }
}
