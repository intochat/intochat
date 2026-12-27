import 'dart:async';
import 'dart:math' as math;
import 'dart:typed_data';
import 'dart:ui' as ui;

import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:flutter/rendering.dart';
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/runtime/transport/host_env.dart';

final class IcDesktopFrameExporter extends StatefulWidget {
  const IcDesktopFrameExporter({super.key, required this.child});

  final Widget child;

  @override
  State<IcDesktopFrameExporter> createState() => _IcDesktopFrameExporterState();
}

final class _IcDesktopFrameExporterState extends State<IcDesktopFrameExporter> {
  final GlobalKey _boundaryKey = GlobalKey();
  Timer? _timer;
  int _ticks = 0;
  int _exports = 0;
  bool _busy = false;

  bool get _enabled =>
      !kIsWeb &&
      !IntoChatOSHostEnv.isSecureWindow &&
      (IntoChatOSHostEnv.cliFrameDumpPath?.isNotEmpty ?? false);

  @override
  void initState() {
    super.initState();
    if (_enabled) {
      _timer = Timer.periodic(
        const Duration(milliseconds: 450),
        (_) => unawaited(_onTick()),
      );
    }
  }

  Future<void> _onTick() async {
    if (!mounted) return;
    _ticks++;
    WidgetsBinding.instance.scheduleForcedFrame();
    if (_ticks < 4 || _exports >= 4 || _busy) return;
    final dumpPath = IntoChatOSHostEnv.cliFrameDumpPath;
    if (dumpPath == null || dumpPath.isEmpty) return;
    final ro = _boundaryKey.currentContext?.findRenderObject();
    if (ro is! RenderRepaintBoundary || !ro.hasSize) return;
    if (ro.size.width < 200 || ro.size.height < 200) return;

    _busy = true;
    try {
      final dpr = View.maybeOf(context)?.devicePixelRatio ?? 1.0;
      final image = await ro.toImage(pixelRatio: dpr);
      final data = await image.toByteData(format: ui.ImageByteFormat.rawRgba);
      final w = image.width;
      final h = image.height;
      image.dispose();
      if (data == null || w < 200 || h < 200) return;

      final rgba = data.buffer.asUint8List(
        data.offsetInBytes,
        data.lengthInBytes,
      );
      if (_countSampledColors(rgba, w, h) <= 8) return;

      final payload = Uint8List(8 + rgba.length);
      final header = ByteData.view(payload.buffer);
      header.setInt32(0, w, Endian.little);
      header.setInt32(4, h, Endian.little);
      payload.setRange(8, payload.length, rgba);
      await IntoChatOSHostEnv.writeFrameDump(dumpPath, payload);

      _exports++;
      if (_exports >= 4) {
        _timer?.cancel();
        _timer = null;
      }
    } catch (_) {
    } finally {
      _busy = false;
    }
  }

  static int _countSampledColors(Uint8List rgba, int width, int height) {
    final colors = <int>{};
    final stepX = math.max(1, width ~/ 40);
    final stepY = math.max(1, height ~/ 40);
    for (var y = 0; y < height; y += stepY) {
      for (var x = 0; x < width; x += stepX) {
        final idx = (y * width + x) * 4;
        if (idx + 2 >= rgba.length) continue;
        colors.add((rgba[idx] << 16) | (rgba[idx + 1] << 8) | rgba[idx + 2]);
      }
    }
    return colors.length;
  }

  @override
  void dispose() {
    _timer?.cancel();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    if (!_enabled) return widget.child;
    return RepaintBoundary(key: _boundaryKey, child: widget.child);
  }
}
