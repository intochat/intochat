import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/features/studios/artcraft_embed_controller.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';

Widget buildArtCraftEmbed({
  required String studioId,
  required String embedUrl,
  String? documentPath,
  KernelClient? kernelClient,
  ArtCraftEmbedController? controller,
  ValueChanged<bool>? onDirtyChanged,
  ValueChanged<String>? onDocumentChanged,
  void Function(String saveId, String suggestedName, String currentPath)?
  onPickSaveTarget,
  void Function(String reqId, String accept, bool multiple)? onRequestFsOpen,
  required VoidCallback onReload,
}) => Center(child: Text('ArtCraft $studioId viewport ($embedUrl)'));
