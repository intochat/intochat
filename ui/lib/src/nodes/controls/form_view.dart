import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../generated/node_commands.dart';
import '../../primitives/primitives.dart';
import '../node_context.dart';

// --- src/nodes/form_view.dart ---
Widget renderFormView(FormViewNode node, NodeContext ctx) =>
    _FormView(node: node, ctx: ctx);

class _FormView extends StatefulWidget {
  const _FormView({required this.node, required this.ctx});
  final FormViewNode node;
  final NodeContext ctx;

  @override
  State<_FormView> createState() => _FormViewState();
}

class _FormViewState extends State<_FormView> {
  final _controllers = <String, TextEditingController>{};
  final _typed = <String>{};
  String? _secretError;

  FormProps get _props => FormProps.fromJson(widget.ctx.childProps);

  static bool _isSecret(FormInput field) => field.kind == FormFieldKind.secret;

  // The value drawn until the person types: the parent's, else the last
  // submitted one; a secret field always starts empty.
  String _current(FormInput field) {
    if (_isSecret(field)) return '';
    if (field.value != null) return field.value!;
    for (final value in widget.node.values) {
      if (value.key == field.key) return value.value;
    }
    return '';
  }

  TextEditingController _controller(FormInput field) =>
      _controllers.putIfAbsent(field.key, () {
        final controller = TextEditingController(text: _current(field));
        controller.addListener(() => _typed.add(field.key));
        return controller;
      });

  @override
  void didUpdateWidget(covariant _FormView oldWidget) {
    super.didUpdateWidget(oldWidget);
    // A field the person has not typed in follows the parent's and the neuron's current value.
    for (final field in _props.fields) {
      final controller = _controllers[field.key];
      if (controller == null ||
          _isSecret(field) ||
          _typed.contains(field.key)) {
        continue;
      }
      final current = _current(field);
      if (controller.text != current) {
        controller.text = current;
        _typed.remove(field.key);
      }
    }
  }

  @override
  void dispose() {
    for (final controller in _controllers.values) {
      controller.dispose();
    }
    super.dispose();
  }

  // Stores each typed secret in the person's vault and returns the references
  // by field key; null when a store failed, so nothing is submitted and the
  // vault's own reason is shown on the field.
  Future<Map<String, String>?> _storeSecrets(List<FormInput> secrets) async {
    final store = widget.ctx.storeSecret;
    final refs = <String, String>{};
    for (final field in secrets) {
      final text = _controller(field).text;
      if (store == null || text.isEmpty) continue;
      try {
        refs[field.key] = await store(
          '${widget.ctx.view}/${field.key}',
          field.label,
          text,
        );
      } on Object catch (error) {
        if (mounted) {
          setState(() => _secretError = secretStoreFailureText(error));
        }
        return null;
      }
    }
    return refs;
  }

  Future<void> _submit(FormProps props) async {
    final editable = props.fields.where((field) => !field.isReadOnly).toList();
    final secrets = editable.where(_isSecret).toList();
    final secretRefs = await _storeSecrets(secrets);
    if (!mounted) return;
    if (secretRefs == null) {
      return;
    }
    // A stored secret leaves the screen; only its reference is sent.
    for (final field in secrets) {
      _controller(field).clear();
    }
    setState(() => _secretError = null);
    await actFormSubmit(
      widget.ctx,
      '.',
      values: {
        for (final field in editable)
          if (!_isSecret(field)) field.key: _controller(field).text,
      },
      secretRefs: secretRefs,
    );
    if (!mounted) return;
    // Every field now follows the parent's or the neuron's value again.
    _typed.clear();
  }

  @override
  Widget build(BuildContext context) {
    final props = _props;
    final enabled = props.isEnabled && widget.ctx.interactive;
    return Semantics(
      label: controlNameOf(
        props.automationName,
        props.submitLabel,
        widget.node.key,
      ),
      enabled: enabled,
      container: true,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        mainAxisSize: MainAxisSize.min,
        children: [
          for (final field in props.fields)
            Padding(
              padding: const EdgeInsets.only(bottom: 8),
              child: UiMixField(
                fieldKey: ValueKey('form_field_${field.key}'),
                label: field.label,
                controller: _controller(field),
                placeholder: field.placeholder,
                multiline: field.kind == FormFieldKind.multiline,
                secret: _isSecret(field),
                error: _isSecret(field) ? _secretError : null,
                keyboardType: field.kind == FormFieldKind.number
                    ? const TextInputType.numberWithOptions(decimal: true)
                    : null,
                enabled:
                    enabled &&
                    !field.isReadOnly &&
                    (!_isSecret(field) || widget.ctx.storeSecret != null),
              ),
            ),
          Align(
            alignment: Alignment.centerLeft,
            child: UiMixButton.preset(
              key: const ValueKey('form_submit'),
              label: props.submitLabel,
              onPressed: enabled ? () => _submit(props) : null,
            ),
          ),
        ],
      ),
    );
  }
}

/// What a person reads when the vault refused a secret: the claim prompt for a
/// guest brain (HTTP 428), else the vault's own diagnostic.
String secretStoreFailureText(Object error) {
  if (error is UiRequestException) {
    if (error.statusCode == 428) {
      return 'Save your brain to keep secrets: use Save My Brain, then try again.';
    }
    final reason = error.detail ?? error.error ?? error.status;
    return reason == null || reason.isEmpty
        ? 'Secret not stored (HTTP ${error.statusCode}).'
        : 'Secret not stored: $reason';
  }
  if (error is StateError) return 'Secret not stored: ${error.message}';
  return 'Secret not stored: $error';
}

