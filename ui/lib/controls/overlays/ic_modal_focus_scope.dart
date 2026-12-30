import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

/// Shared modal focus-trap and route-semantics wrapper (WCAG 2.2 SC 2.4.3,
/// SC 4.1.2, SC 2.1.2).
///
/// - Captures [FocusManager.instance.primaryFocus] on mount and restores it on
///   dispose when [restoreFocus] is true and the prior node is still mounted
///   and focusable.
/// - Wraps modal content in a [FocusScope] and [FocusTraversalGroup] so `Tab`
///   and `Shift+Tab` cycle inside the modal boundary.
/// - Exposes [Semantics] with `scopesRoute: true`, `namesRoute: true`, and
///   `explicitChildNodes: true` so assistive technologies identify the active
///   modal boundary and accessible name.
/// - Binds `Escape` via [CallbackShortcuts] when [onDismiss] is provided.
final class IcModalFocusScope extends StatefulWidget {
  const IcModalFocusScope({
    super.key,
    required this.child,
    this.label,
    this.onDismiss,
    this.focusScopeNode,
    this.autofocus = true,
    this.restoreFocus = true,
    this.traversalPolicy,
  });

  final Widget child;
  final String? label;
  final VoidCallback? onDismiss;
  final FocusScopeNode? focusScopeNode;
  final bool autofocus;
  final bool restoreFocus;
  final FocusTraversalPolicy? traversalPolicy;

  @override
  State<IcModalFocusScope> createState() => _IcModalFocusScopeState();
}

final class _IcModalFocusScopeState extends State<IcModalFocusScope> {
  FocusScopeNode? _ownedScopeNode;
  FocusNode? _previousFocus;

  FocusScopeNode get _scopeNode =>
      widget.focusScopeNode ??
      (_ownedScopeNode ??= FocusScopeNode(
        debugLabel: widget.label ?? 'IcModalFocusScope',
      ));

  @override
  void initState() {
    super.initState();
    _previousFocus = FocusManager.instance.primaryFocus;
    if (widget.autofocus) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted && !_scopeNode.hasFocus) {
          _scopeNode.requestFocus();
        }
      });
    }
  }

  @override
  void didUpdateWidget(covariant IcModalFocusScope oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.focusScopeNode != widget.focusScopeNode) {
      if (widget.focusScopeNode != null) {
        _ownedScopeNode?.dispose();
        _ownedScopeNode = null;
      }
    }
  }

  @override
  void dispose() {
    final previous = _previousFocus;
    _previousFocus = null;
    _ownedScopeNode?.dispose();
    _ownedScopeNode = null;
    super.dispose();
    if (widget.restoreFocus &&
        previous != null &&
        previous.context != null &&
        previous.canRequestFocus) {
      previous.requestFocus();
    }
  }

  @override
  Widget build(BuildContext context) {
    Widget content = FocusTraversalGroup(
      policy: widget.traversalPolicy ?? ReadingOrderTraversalPolicy(),
      child: FocusScope(
        node: _scopeNode,
        autofocus: widget.autofocus,
        child: widget.child,
      ),
    );

    if (widget.onDismiss != null) {
      content = CallbackShortcuts(
        bindings: {
          const SingleActivator(LogicalKeyboardKey.escape): widget.onDismiss!,
        },
        child: content,
      );
    }

    return Semantics(
      scopesRoute: true,
      namesRoute: true,
      explicitChildNodes: true,
      label: widget.label,
      child: content,
    );
  }
}
