import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../src/core/ui_client.dart' show UiRequestException;
import '../src/nodes/controls/form_view.dart' show secretStoreFailureText;

/// The shell's Secret Vault sheet for `os://window/secure`: works the same in
/// the browser and on desktop because the secret goes straight to the vault
/// through [store] and only its reference is ever kept.
class SecretVaultSheet extends StatefulWidget {
  const SecretVaultSheet({
    super.key,
    required this.store,
    this.initialName,
    this.initialLabel,
    this.onClaimRequired,
  });

  final SecretStore store;
  final String? initialName;
  final String? initialLabel;

  /// Called when the vault answers that this guest brain must be saved first.
  final VoidCallback? onClaimRequired;

  @override
  State<SecretVaultSheet> createState() => _SecretVaultSheetState();
}

class _SecretVaultSheetState extends State<SecretVaultSheet> {
  late final TextEditingController _name = TextEditingController(
    text: widget.initialName ?? '',
  );
  late final TextEditingController _label = TextEditingController(
    text: widget.initialLabel ?? '',
  );
  final TextEditingController _value = TextEditingController();
  String? _error;
  String? _saved;
  bool _busy = false;

  @override
  void dispose() {
    _name.dispose();
    _label.dispose();
    _value.dispose();
    super.dispose();
  }

  Future<void> _save() async {
    final name = _name.text.trim();
    final value = _value.text;
    if (name.isEmpty || value.isEmpty) {
      setState(() => _error = 'Name the secret and type its value.');
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final label = _label.text.trim().isEmpty ? name : _label.text.trim();
      final reference = await widget.store(name, label, value);
      // The sheet may have closed while the vault answered.
      if (!mounted) return;
      _value.clear();
      setState(() {
        _busy = false;
        _saved = reference;
      });
    } on Object catch (error) {
      if (!mounted) return;
      setState(() {
        _busy = false;
        _error = secretStoreFailureText(error);
      });
      if (error is UiRequestException && error.statusCode == 428) {
        widget.onClaimRequired?.call();
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    return ConstrainedBox(
      constraints: const BoxConstraints(maxWidth: 480),
      child: Padding(
        padding: const EdgeInsets.all(20),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text('Secret Vault', style: theme.textTheme.titleMedium),
            const SizedBox(height: 4),
            Text(
              'Sealed in your personal vault. Apps only ever see a reference.',
              style: theme.textTheme.bodySmall,
            ),
            const SizedBox(height: 16),
            TextField(
              key: const ValueKey('secret_vault_name'),
              controller: _name,
              decoration: const InputDecoration(labelText: 'Name'),
            ),
            TextField(
              key: const ValueKey('secret_vault_label'),
              controller: _label,
              decoration: const InputDecoration(labelText: 'Label (optional)'),
            ),
            TextField(
              key: const ValueKey('secret_vault_value'),
              controller: _value,
              obscureText: true,
              decoration: InputDecoration(
                labelText: 'Secret value',
                errorText: _error,
              ),
              onSubmitted: (_) => _busy ? null : _save(),
            ),
            if (_saved case final String reference) ...[
              const SizedBox(height: 8),
              Text(
                'Saved as $reference',
                key: const ValueKey('secret_vault_saved'),
                style: theme.textTheme.bodySmall,
              ),
            ],
            const SizedBox(height: 16),
            Row(
              mainAxisAlignment: MainAxisAlignment.end,
              children: [
                TextButton(
                  onPressed: () => Navigator.of(context).maybePop(),
                  child: const Text('Close'),
                ),
                const SizedBox(width: 8),
                FilledButton(
                  key: const ValueKey('secret_vault_save'),
                  onPressed: _busy ? null : _save,
                  child: const Text('Save to vault'),
                ),
              ],
            ),
          ],
        ),
      ),
    );
  }
}
