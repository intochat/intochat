import 'package:flutter/widgets.dart';

final class IcScrollViewer extends StatefulWidget {
  const IcScrollViewer({
    super.key,
    required this.child,
    this.maxContentWidth,
    this.padding = 0,
    this.stickToBottom = false,
  });

  final Widget child;
  final double? maxContentWidth;
  final double padding;
  final bool stickToBottom;

  @override
  State<IcScrollViewer> createState() => _IcScrollViewerState();
}

final class _IcScrollViewerState extends State<IcScrollViewer> {
  static const double _bottomThresholdPx = 24.0;

  late final ScrollController _controller;
  bool _pinnedToBottom = true;

  @override
  void initState() {
    super.initState();
    _controller = ScrollController();
    if (widget.stickToBottom) {
      _scheduleScrollToBottom();
    }
  }

  @override
  void didUpdateWidget(covariant IcScrollViewer oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (widget.stickToBottom && !oldWidget.stickToBottom) {
      _pinnedToBottom = true;
    }
    if (widget.stickToBottom && _pinnedToBottom) {
      _scheduleScrollToBottom();
    }
  }

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  void _scheduleScrollToBottom() {
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted || !_pinnedToBottom || !_controller.hasClients) {
        return;
      }
      final position = _controller.position;
      final target = position.maxScrollExtent;
      if (target > position.pixels) {
        _controller.jumpTo(target);
      }
    });
  }

  bool _handleScrollNotification(ScrollNotification notification) {
    if (!widget.stickToBottom) {
      return false;
    }
    final metrics = notification.metrics;
    final distanceFromBottom = metrics.maxScrollExtent - metrics.pixels;
    final atBottom = distanceFromBottom <= _bottomThresholdPx;
    if (notification is UserScrollNotification ||
        notification is ScrollUpdateNotification) {
      _pinnedToBottom = atBottom;
    }
    return false;
  }

  @override
  Widget build(BuildContext context) {
    Widget body = Padding(
      padding: EdgeInsets.all(widget.padding),
      child: widget.child,
    );
    if (widget.maxContentWidth != null && widget.maxContentWidth! > 0) {
      body = Align(
        alignment: Alignment.topCenter,
        child: ConstrainedBox(
          constraints: BoxConstraints(maxWidth: widget.maxContentWidth!),
          child: body,
        ),
      );
    }
    return NotificationListener<ScrollNotification>(
      onNotification: _handleScrollNotification,
      child: SingleChildScrollView(controller: _controller, child: body),
    );
  }
}
