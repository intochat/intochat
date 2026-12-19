import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../generated/node_commands.dart';
import '../../primitives/primitives.dart';
import '../node_context.dart';

// --- src/nodes/search_box_view.dart ---
Widget renderSearchBoxView(SearchBoxViewNode node, NodeContext ctx) =>
    _SearchBoxControlView(
      key: ValueKey('searchBox:${node.key}'),
      node: node,
      ctx: ctx,
    );

class _SearchBoxControlView extends StatefulWidget {
  const _SearchBoxControlView({
    super.key,
    required this.node,
    required this.ctx,
  });

  final SearchBoxViewNode node;
  final NodeContext ctx;

  @override
  State<_SearchBoxControlView> createState() => _SearchBoxControlViewState();
}

class _SearchBoxControlViewState extends State<_SearchBoxControlView> {
  static const _debounceDuration = Duration(milliseconds: 140);
  late final TextEditingController _controller;
  final FocusNode _focus = FocusNode();
  Timer? _debounce;
  bool _dirty = false;
  int _sent = 0;

  String _serverQuery() {
    final props = SearchBoxProps.fromJson(widget.ctx.childProps);
    return props.value ?? widget.node.query;
  }

  @override
  void initState() {
    super.initState();
    _controller = TextEditingController(text: _serverQuery());
    _focus.addListener(_onFocusChange);
  }

  @override
  void didUpdateWidget(covariant _SearchBoxControlView oldWidget) {
    super.didUpdateWidget(oldWidget);
    final incoming = _serverQuery();
    if (!_focus.hasFocus && !_dirty && _controller.text != incoming) {
      _controller.text = incoming;
    }
  }

  void _onFocusChange() {
    if (!_focus.hasFocus && _debounce != null) {
      _flush();
    }
  }

  void _onChanged(String value) {
    _dirty = true;
    _debounce?.cancel();
    if (value.isEmpty) {
      _flush();
      return;
    }
    _debounce = Timer(_debounceDuration, _flush);
  }

  void _flush() {
    _debounce?.cancel();
    _debounce = null;
    final current = _controller.text;
    final token = ++_sent;
    unawaited(
      actSearchBoxSearch(widget.ctx, '.', value: current)
          .whenComplete(() {
            if (token == _sent) _dirty = false;
          })
          .catchError((Object _) => ActivationOutcome.refused),
    );
  }

  @override
  void dispose() {
    _debounce?.cancel();
    _focus.removeListener(_onFocusChange);
    _focus.dispose();
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final props = SearchBoxProps.fromJson(widget.ctx.childProps);
    final enabled = props.isEnabled && widget.ctx.interactive;
    return Semantics(
      label: controlNameOf(
        props.automationName,
        props.placeholder,
        widget.node.key,
      ),
      container: true,
      enabled: enabled,
      child: UiMixField(
        label: '',
        controller: _controller,
        focusNode: _focus,
        placeholder: props.placeholder,
        clearable: true,
        leadingIcon: 'search',
        autocorrect: false,
        enabled: enabled,
        onChanged: enabled ? _onChanged : null,
        onSubmitted: enabled ? (_) => _flush() : null,
      ),
    );
  }
}
