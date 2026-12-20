part of 'files_sheets.dart';

class _NewTextFileDialog extends StatefulWidget {
  const _NewTextFileDialog({required this.onCreate});

  final Future<void> Function(String name, String content) onCreate;

  @override
  State<_NewTextFileDialog> createState() => _NewTextFileDialogState();
}

class _NewTextFileDialogState extends State<_NewTextFileDialog> {
  final _nameCtrl = TextEditingController();
  final _contentCtrl = TextEditingController();
  String? _error;
  bool _busy = false;

  @override
  void dispose() {
    _nameCtrl.dispose();
    _contentCtrl.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    final name = _nameCtrl.text.trim();
    if (name.isEmpty) {
      setState(() => _error = 'Enter a file name.');
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await widget.onCreate(name, _contentCtrl.text);
      if (mounted) Navigator.of(context).pop();
    } catch (e) {
      if (mounted) {
        setState(() {
          _busy = false;
          _error = '$e';
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    return NakedDialog(
      semanticLabel: 'New Text File',
      child: _dialogFrame(
        context,
        title: 'New Text File',
        width: 480,
        body: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            UiMixField(
              label: 'File name',
              controller: _nameCtrl,
              placeholder: 'notes.md',
              error: _error,
              autofocus: true,
              enabled: !_busy,
              fieldKey: const ValueKey('files-dialog-text-name'),
            ),
            const SizedBox(height: 12),
            UiMixField(
              label: 'Content',
              controller: _contentCtrl,
              placeholder: 'Write text content…',
              multiline: true,
              enabled: !_busy,
              fieldKey: const ValueKey('files-dialog-text-content'),
            ),
          ],
        ),
        actions: [
          UiMixButton.preset(
            label: 'Cancel',
            style: UiMixButtonStyle.secondary,
            compact: true,
            enabled: !_busy,
            onPressed: () => Navigator.of(context).pop(),
          ),
          UiMixButton.preset(
            key: const ValueKey('files-dialog-text-create'),
            label: _busy ? 'Saving…' : 'Create File',
            style: UiMixButtonStyle.primary,
            compact: true,
            enabled: !_busy,
            onPressed: _submit,
          ),
        ],
      ),
    );
  }
}

Future<void> showTrashConfirmDialog(
  BuildContext context, {
  required int count,
  required String primaryName,
  required Future<void> Function() onConfirm,
}) async {
  var busy = false;
  final c = UiColors.of(context);
  final prompt = count == 1
      ? 'Move "$primaryName" to Trash?'
      : 'Move $count selected items to Trash?';
  await showNakedDialog<void>(
    context: context,
    barrierColor: _sheetBarrier(context),
    builder: (dialogContext) => StatefulBuilder(
      builder: (context, setState) => NakedDialog(
        semanticLabel: 'Move to Trash',
        child: _dialogFrame(
          context,
          title: 'Move to Trash',
          body: Text(prompt, style: UiType.textStyle(14, color: c.textBody)),
          actions: [
            UiMixButton.preset(
              label: 'Cancel',
              style: UiMixButtonStyle.secondary,
              compact: true,
              enabled: !busy,
              onPressed: () => Navigator.of(dialogContext).pop(),
            ),
            UiMixButton.preset(
              key: const ValueKey('files-dialog-trash-confirm'),
              label: busy ? 'Moving…' : 'Move to Trash',
              style: UiMixButtonStyle.danger,
              compact: true,
              enabled: !busy,
              onPressed: () async {
                setState(() => busy = true);
                try {
                  await onConfirm();
                  if (dialogContext.mounted) Navigator.of(dialogContext).pop();
                } catch (_) {
                  if (dialogContext.mounted) setState(() => busy = false);
                }
              },
            ),
          ],
        ),
      ),
    ),
  );
}

Future<void> showOperationsDialog(
  BuildContext context, {
  required FilesWorkspaceController controller,
}) async {
  await showNakedDialog<void>(
    context: context,
    barrierColor: _sheetBarrier(context),
    builder: (dialogContext) => ListenableBuilder(
      listenable: controller,
      builder: (context, _) {
        final c = UiColors.of(context);
        final ops = controller.operations;
        return NakedDialog(
          semanticLabel: 'File Operations',
          child: _dialogFrame(
            context,
            title: 'File Operations',
            width: 440,
            body: ops.isEmpty
                ? Text(
                    'No active or recent operations.',
                    style: UiType.textStyle(13.5, color: c.textMuted),
                  )
                : Column(
                    mainAxisSize: MainAxisSize.min,
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      for (final op in ops)
                        Padding(
                          padding: const EdgeInsets.only(bottom: 10),
                          child: Row(
                            children: [
                              Expanded(
                                child: Column(
                                  crossAxisAlignment: CrossAxisAlignment.start,
                                  children: [
                                    Text(
                                      op.label,
                                      style: UiType.textStyle(
                                        13,
                                        weight: FontWeight.w500,
                                        color: c.textStrong,
                                      ),
                                      maxLines: 1,
                                      overflow: TextOverflow.ellipsis,
                                    ),
                                    const SizedBox(height: 4),
                                    SizedBox(
                                      height: 4,
                                      child: ColoredBox(
                                        color: c.surfaceSunk,
                                        child: Align(
                                          alignment: Alignment.centerLeft,
                                          child: FractionallySizedBox(
                                            widthFactor:
                                                (op.done ? 1.0 : op.fraction)
                                                    .clamp(0.0, 1.0),
                                            child: ColoredBox(
                                              color: op.failed
                                                  ? c.error
                                                  : c.accent,
                                            ),
                                          ),
                                        ),
                                      ),
                                    ),
                                    if (op.status.isNotEmpty) ...[
                                      const SizedBox(height: 2),
                                      Text(
                                        op.status,
                                        style: UiType.textStyle(
                                          11.5,
                                          color: c.textMuted,
                                        ),
                                      ),
                                    ],
                                  ],
                                ),
                              ),
                              if (op.isActive) ...[
                                const SizedBox(width: 8),
                                UiMixIconButton(
                                  icon: LucideIcons.x,
                                  tooltip: 'Cancel operation',
                                  onPressed: () =>
                                      controller.cancelOperation(op.id),
                                ),
                              ],
                            ],
                          ),
                        ),
                    ],
                  ),
            actions: [
              UiMixButton.preset(
                label: 'Close',
                style: UiMixButtonStyle.secondary,
                compact: true,
                onPressed: () => Navigator.of(dialogContext).pop(),
              ),
            ],
          ),
        );
      },
    ),
  );
}
