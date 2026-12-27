import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/layout/ic_panel.dart';

Widget buildPlatformWebViewport({
  required String title,
  required String url,
  required VoidCallback onReload,
}) => IcPanel(title: title, subtitle: url, child: Text(url));
