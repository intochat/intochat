import 'package:flutter/material.dart';

Widget buildArtCraftEmbed({
  required String studioId,
  required String embedUrl,
  required Map<String, dynamic>? studioState,
  required bool loading,
  required String? error,
  required VoidCallback onReload,
}) {
  return Center(
    child: Padding(
      padding: const EdgeInsets.all(24),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          Text(
            studioId,
            style: const TextStyle(fontWeight: FontWeight.w600, fontSize: 16),
          ),
          const SizedBox(height: 8),
          Text(
            error ?? embedUrl,
            textAlign: TextAlign.center,
          ),
          const SizedBox(height: 12),
          OutlinedButton.icon(
            onPressed: onReload,
            icon: const Icon(Icons.refresh, size: 16),
            label: const Text('Reload'),
          ),
        ],
      ),
    ),
  );
}
