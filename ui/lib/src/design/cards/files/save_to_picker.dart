import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../../theme/colors/ui_colors.dart';
import '../../../theme/mix/ui_theme.dart';
import '../../../theme/tokens/ui_shadows.dart';
import '../../../theme/tokens/ui_tokens.dart';
import '../../keys.dart';
import '../card_shell.dart';

enum SaveToState { pending, saving, saved, cancelled }

class SaveToData {
  SaveToData({
    required this.fileName,
    required this.folder,
    required this.folders,
    required this.icon,
    this.why,
    this.decidedBy = 'Owner',
    this.decidedAt,
  });

  /// Pre-filled from the naming convention; the person corrects it in place.
  String fileName;

  /// Pre-filled from the project structure, e.g. "IntoChat storage › 30 Projects › Acme Corp".
  String folder;

  /// Other folders that fit, for the folder menu.
  final List<String> folders;
  final IconData icon;

  /// Why this folder: "It's the project folder for Acme Corp."
  final String? why;

  String decidedBy;
  String? decidedAt;
}

/// Save-to picker: when Ino must choose where a file goes. Folder and name
/// are pre-filled; the person corrects them in place and approves. Never a form.
class SaveToPicker extends StatefulWidget {
  const SaveToPicker({
    super.key,
    required this.source,
    required this.data,
    required this.state,
    this.onApprove,
    this.onCancel,
  });

  final CardSource source;
  final SaveToData data;
  final SaveToState state;
  final VoidCallback? onApprove;
  final VoidCallback? onCancel;

  @override
  State<SaveToPicker> createState() => _SaveToPickerState();
}

class _SaveToPickerState extends State<SaveToPicker> {
  bool _editingName = false;
  bool _foldersOpen = false;

  /// Started from the keyboard: Return or Esc go back to the card's list.
  bool _byKey = false;
  late final _name = TextEditingController(text: widget.data.fileName);
  final _focus = FocusNode();

  @override
  void initState() {
    super.initState();
    _focus.addListener(() {
      if (!_focus.hasFocus && _editingName) _commitName(back: false);
    });
  }

  @override
  void dispose() {
    _name.dispose();
    _focus.dispose();
    super.dispose();
  }

  void _commitName({bool back = true}) {
    final t = _name.text.trim();
    if (t.isNotEmpty) widget.data.fileName = t;
    setState(() => _editingName = false);
    if (back && _byKey) PromptKeys.maybeOf(context)?.refocus();
    _byKey = false;
  }

  void _startName({bool byKey = false}) {
    _byKey = byKey;
    setState(() => _editingName = true);
    WidgetsBinding.instance.addPostFrameCallback((_) {
      final dot = _name.text.lastIndexOf('.');
      _name.selection = TextSelection(
        baseOffset: 0,
        extentOffset: dot > 0 ? dot : _name.text.length,
      );
      _focus.requestFocus();
    });
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final d = widget.data;
    if (widget.state == SaveToState.saved ||
        widget.state == SaveToState.cancelled) {
      final saved = widget.state == SaveToState.saved;
      return CardResult(
        source: widget.source,
        tone: saved ? ResultTone.done : ResultTone.rejected,
        text: saved
            ? 'Saved by ${d.decidedBy}${d.decidedAt == null ? '' : ', ${d.decidedAt}'}'
            : 'Not saved',
        detail: saved ? '${d.fileName} in ${d.folder}' : d.fileName,
      );
    }
    final pending = widget.state == SaveToState.pending;
    Widget editableRow({
      required String label,
      required Widget value,
      required VoidCallback? onEdit,
      VoidCallback? onKey,
    }) => Padding(
      padding: const EdgeInsets.symmetric(vertical: 6),
      child: Row(
        children: [
          SizedBox(
            width: 64,
            child: Text(label, style: UiType.textStyle(13, color: c.textMuted)),
          ),
          Expanded(
            child: Stop(
              onActivate: onKey ?? onEdit,
              builder: (context, v) => MouseRegion(
                cursor: onEdit == null
                    ? MouseCursor.defer
                    : SystemMouseCursors.click,
                child: GestureDetector(
                  onTap: onEdit,
                  child: SelectionRing(
                    on: v.selected,
                    radius: tokens.sm,
                    child: Container(
                      constraints: const BoxConstraints(minHeight: 34),
                      padding: const EdgeInsets.symmetric(
                        horizontal: 10,
                        vertical: 7,
                      ),
                      decoration: BoxDecoration(
                        color: c.surfaceSunk,
                        borderRadius: BorderRadius.circular(tokens.sm),
                        border: Border.all(color: c.borderHairline),
                      ),
                      child: value,
                    ),
                  ),
                ),
              ),
            ),
          ),
        ],
      ),
    );

    return CardShell(
      source: widget.source,
      status: pending
          ? CardChip(
              label: 'Needs you',
              fg: c.textStrong,
              bg: c.accentTint,
              icon: Icon(LucideIcons.hand, size: 12, color: c.accent),
            )
          : null,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        mainAxisSize: MainAxisSize.min,
        children: [
          Text(
            'Save it here?',
            style: UiType.displayStyle(
              15,
              weight: FontWeight.w700,
              color: c.textStrong,
            ),
          ),
          if (d.why != null) ...[
            const SizedBox(height: 4),
            Text(
              d.why!,
              style: UiType.textStyle(13, color: c.textMuted, height: 1.4),
            ),
          ],
          const SizedBox(height: 10),
          editableRow(
            label: 'Name',
            onEdit: pending && !_editingName ? _startName : null,
            onKey: pending && !_editingName
                ? () => _startName(byKey: true)
                : null,
            value: Row(
              children: [
                Icon(d.icon, size: 15, color: c.accent),
                const SizedBox(width: 8),
                Expanded(
                  child: _editingName
                      ? Focus(
                          onKeyEvent: (_, e) {
                            if (e is KeyDownEvent &&
                                e.logicalKey == LogicalKeyboardKey.escape) {
                              _name.text = d.fileName;
                              _commitName();
                              return KeyEventResult.handled;
                            }
                            return KeyEventResult.ignored;
                          },
                          child: EditableText(
                            controller: _name,
                            focusNode: _focus,
                            style: UiType.textStyle(
                              13.5,
                              weight: FontWeight.w600,
                              color: c.textStrong,
                            ),
                            cursorColor: c.accent,
                            backgroundCursorColor: c.textSubtle,
                            selectionColor: c.accentTint,
                            maxLines: 1,
                            onEditingComplete: () {},
                            onSubmitted: (_) => _commitName(),
                          ),
                        )
                      : Text(
                          d.fileName,
                          style: UiType.textStyle(
                            13.5,
                            weight: FontWeight.w600,
                            color: c.textStrong,
                          ),
                        ),
                ),
                if (pending && !_editingName)
                  Icon(LucideIcons.pencil, size: 13, color: c.textMuted),
              ],
            ),
          ),
          editableRow(
            label: 'Folder',
            onEdit: pending
                ? () => setState(() => _foldersOpen = !_foldersOpen)
                : null,
            value: Row(
              children: [
                Icon(LucideIcons.folder, size: 15, color: c.accent),
                const SizedBox(width: 8),
                Expanded(
                  child: Text(
                    d.folder,
                    style: UiType.textStyle(
                      13.5,
                      weight: FontWeight.w600,
                      color: c.textStrong,
                    ),
                  ),
                ),
                if (pending)
                  Icon(
                    LucideIcons.chevronsUpDown,
                    size: 14,
                    color: c.textMuted,
                  ),
              ],
            ),
          ),
          if (_foldersOpen && pending)
            Container(
              margin: const EdgeInsets.only(left: 64, top: 2, bottom: 6),
              padding: const EdgeInsets.all(4),
              decoration: BoxDecoration(
                color: c.surfaceCard,
                borderRadius: BorderRadius.circular(tokens.sm),
                border: Border.all(color: c.borderInput),
                boxShadow: UiShadows.md(c),
              ),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  for (final f in d.folders)
                    _FolderOption(
                      label: f,
                      selected: f == d.folder,
                      onTap: () => setState(() {
                        d.folder = f;
                        _foldersOpen = false;
                      }),
                    ),
                ],
              ),
            ),
          const SizedBox(height: 12),
          if (widget.state == SaveToState.saving)
            const CardWorking(text: 'Saving')
          else
            PromptOptions(
              options: [
                PromptOption(
                  'Save here',
                  onTap: () {
                    if (_editingName) _commitName(back: false);
                    widget.onApprove?.call();
                  },
                ),
                PromptOption('Don\'t save', onTap: widget.onCancel),
              ],
            ),
        ],
      ),
    );
  }
}

class _FolderOption extends StatefulWidget {
  const _FolderOption({
    required this.label,
    required this.selected,
    required this.onTap,
  });

  final String label;
  final bool selected;
  final VoidCallback onTap;

  @override
  State<_FolderOption> createState() => _FolderOptionState();
}

class _FolderOptionState extends State<_FolderOption> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Stop(
      onActivate: widget.onTap,
      builder: (context, v) {
        final lit = _hover || v.selected;
        return MouseRegion(
          cursor: SystemMouseCursors.click,
          onEnter: (_) => setState(() => _hover = true),
          onExit: (_) => setState(() => _hover = false),
          child: GestureDetector(
            onTap: widget.onTap,
            child: Container(
              padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 7),
              decoration: BoxDecoration(
                color: lit ? c.accent : UiColors.transparent,
                borderRadius: BorderRadius.circular(tokens.xs),
              ),
              child: Row(
                children: [
                  Expanded(
                    child: Text(
                      widget.label,
                      style: UiType.textStyle(
                        13,
                        weight: FontWeight.w500,
                        color: lit ? c.onAccent : c.textBody,
                      ),
                    ),
                  ),
                  if (widget.selected)
                    Icon(
                      LucideIcons.check,
                      size: 14,
                      color: lit ? c.onAccent : c.accent,
                    ),
                ],
              ),
            ),
          ),
        );
      },
    );
  }
}
