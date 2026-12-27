import 'package:flutter/widgets.dart';

Widget buildArtCraftEmbed({
  required String studioId,
  required String embedUrl,
  String? documentPath,
  required VoidCallback onReload,
}) => Center(
  child: Text('ArtCraft $studioId viewport ($embedUrl)'),
);
