import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_menu_flyout.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcMenuAnchor extends StatefulWidget {
  const IcMenuAnchor({
    super.key,
    required this.items,
    required this.onSelected,
    required this.builder,
  });

  final List<IcMenuItem> items;
  final ValueChanged<IcMenuItem>? onSelected;
  final Widget Function(BuildContext context, bool isOpen, VoidCallback toggle)
  builder;

  @override
  State<IcMenuAnchor> createState() => _IcMenuAnchorState();
}

final class _IcMenuAnchorState extends State<IcMenuAnchor> {
  final _link = LayerLink();
  final _portal = OverlayPortalController();

  void _close() {
    if (_portal.isShowing) setState(() => _portal.hide());
  }

  void _toggle() {
    setState(() {
      if (_portal.isShowing) {
        _portal.hide();
      } else {
        _portal.show();
      }
    });
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return CompositedTransformTarget(
      link: _link,
      child: OverlayPortal(
        controller: _portal,
        overlayChildBuilder: (_) => Stack(
          children: [
            Positioned.fill(
              child: GestureDetector(
                behavior: HitTestBehavior.translucent,
                onTap: _close,
              ),
            ),
            CompositedTransformFollower(
              link: _link,
              targetAnchor: Alignment.bottomLeft,
              followerAnchor: Alignment.topLeft,
              offset: Offset(0, t.space.p4),
              child: IcMenuFlyout(
                items: widget.items,
                onSelected: (item) {
                  _close();
                  widget.onSelected?.call(item);
                },
              ),
            ),
          ],
        ),
        child: widget.builder(context, _portal.isShowing, _toggle),
      ),
    );
  }
}
