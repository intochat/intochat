import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:http/http.dart' as http;

import '../../src/composition/brain_session_controller.dart';
import '../../src/generated/workspace_rpc.dart';
import '../shared/json_map_reader.dart';

part 'files_browser_client_models.dart';
part 'files_browser_client_search_models.dart';
part 'files_browser_client_brain.dart';

String formatByteSize(int? bytes) {
  if (bytes == null || bytes < 0) return '—';
  if (bytes < 1024) return '$bytes B';
  const units = ['KB', 'MB', 'GB', 'TB'];
  var value = bytes / 1024.0;
  var unitIndex = 0;
  while (value >= 1024.0 && unitIndex < units.length - 1) {
    value /= 1024.0;
    unitIndex++;
  }
  final formatted = value >= 100
      ? value.toStringAsFixed(0)
      : value >= 10
      ? value.toStringAsFixed(1)
      : value.toStringAsFixed(2);
  return '$formatted ${units[unitIndex]}';
}

abstract interface class FilesBrowserClient {
  Future<List<StorageSummaryDto>> listStorages();

  Future<DirectoryPageDto> browse({
    required String connection,
    String? folderId,
    String? cursor,
    int pageSize = 100,
  });

  Future<SearchResultsDto> search({
    required String query,
    String? connection,
    String? withinFolderId,
    bool everywhere = false,
  });

  Future<FilePreviewDto> preview({
    required String connection,
    required String itemId,
  });

  Future<List<OperationStatusDto>> listOperations();

  Future<void> createFolder({
    required String connection,
    String? parentFolderId,
    required String name,
  });

  Future<void> writeText({
    required String connection,
    String? parentFolderId,
    required String name,
    required String content,
    String conflict = 'fail',
  });

  Future<void> rename({
    required String connection,
    required String itemId,
    required String newName,
  });

  Future<void> transfer({
    required String sourceConnection,
    required String sourceItemId,
    required String destConnection,
    String? destFolderId,
    required bool isMove,
    String conflict = 'fail',
  });

  Future<void> trash({required String connection, required String itemId});

  Future<void> cancelOperation(String operationId);

  Future<Uint8List?> downloadBytes(String contentUrl);

  Future<void> uploadBytes({
    required String uploadTicketBaseUrl,
    required String name,
    required Uint8List bytes,
    String? mimeType,
  });

  Stream<Map<String, dynamic>> watchChanges();
}
