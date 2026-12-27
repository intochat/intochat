import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';

Widget buildArtCraftEmbed({
  required String studioId,
  required String embedUrl,
  String? documentPath,
  KernelClient? kernelClient,
  ValueChanged<bool>? onDirtyChanged,
  required VoidCallback onReload,
}) => Center(child: Text('ArtCraft $studioId viewport ($embedUrl)'));
