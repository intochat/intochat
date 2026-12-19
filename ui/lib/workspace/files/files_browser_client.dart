import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:http/http.dart' as http;

import '../../src/composition/brain_session_controller.dart';
import '../../src/generated/workspace_rpc.dart';
import '../shared/json_map_reader.dart';

/// Formats byte counts into compact human-readable strings (e.g. `14.2 MB`).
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

/// Summary of a connected storage location returned by `ListStorages()`.
final class StorageSummaryDto {
  const StorageSummaryDto({
    required this.connection,
    required this.label,
    required this.kind,
    this.flags = const [],
    this.usedBytes,
    this.totalBytes,
    this.error,
  });

  factory StorageSummaryDto.fromJson(Map<String, dynamic> json) {
    final rawFlags = pickJson(json, 'flags');
    final flags = <String>[];
    if (rawFlags is List) {
      for (final f in rawFlags) {
        flags.add('$f'.toLowerCase());
      }
    } else if (rawFlags is String && rawFlags.isNotEmpty) {
      for (final part in rawFlags.split(',')) {
        final trimmed = part.trim().toLowerCase();
        if (trimmed.isNotEmpty) flags.add(trimmed);
      }
    }
    return StorageSummaryDto(
      connection: jsonStr(json, 'connection', trim: false),
      label: jsonStr(json, 'label', trim: false),
      kind: jsonStr(json, 'kind', trim: false),
      flags: List.unmodifiable(flags),
      usedBytes: jsonIntOrNull(json, 'usedBytes'),
      totalBytes: jsonIntOrNull(json, 'totalBytes'),
      error: jsonStrOrNull(json, 'error', trim: false),
    );
  }

  final String connection;
  final String label;
  final String kind;
  final List<String> flags;
  final int? usedBytes;
  final int? totalBytes;
  final String? error;

  bool get isReadOnly =>
      flags.contains('readonly') || flags.contains('read_only');

  double? get usageFraction {
    final u = usedBytes;
    final t = totalBytes;
    if (u == null || t == null || t <= 0) return null;
    return (u / t).clamp(0.0, 1.0);
  }

  String? get quotaSummary {
    final u = usedBytes;
    final t = totalBytes;
    if (u == null || t == null || t <= 0) return null;
    final free = (t - u).clamp(0, t);
    return '${formatByteSize(free)} free of ${formatByteSize(t)}';
  }
}

/// Breadcrumb segment for the active folder path.
final class BreadcrumbDto {
  const BreadcrumbDto({required this.id, required this.name});

  factory BreadcrumbDto.fromJson(Map<String, dynamic> json) => BreadcrumbDto(
    id:
        jsonStrOrNull(json, 'itemId', trim: false) ??
        jsonStr(json, 'id', trim: false),
    name: jsonStr(json, 'name', trim: false),
  );

  final String id;
  final String name;
}

/// A single file or folder item in a directory listing or search group.
final class FileItemDto {
  const FileItemDto({
    required this.id,
    required this.name,
    required this.kind,
    required this.connection,
    this.sizeBytes,
    this.modifiedAt,
    this.mimeType,
    this.contentUrl,
    this.displayPath,
    this.neuronUri,
    this.parentId,
    this.flags = const [],
  });

  factory FileItemDto.fromJson(
    Map<String, dynamic> json, {
    String fallbackConnection = '',
  }) {
    final rawMod =
        jsonStrOrNull(json, 'modifiedAt', trim: false) ??
        jsonStrOrNull(json, 'modified', trim: false);
    final rawFlags = pickJson(json, 'flags');
    final flags = <String>[];
    if (rawFlags is List) {
      for (final f in rawFlags) {
        flags.add('$f'.toLowerCase());
      }
    }
    return FileItemDto(
      id:
          jsonStrOrNull(json, 'itemId', trim: false) ??
          jsonStr(json, 'id', trim: false),
      name: jsonStr(json, 'name', trim: false),
      kind: jsonStr(json, 'kind', trim: false).toLowerCase(),
      connection:
          jsonStrOrNull(json, 'connection', trim: false) ?? fallbackConnection,
      sizeBytes:
          jsonIntOrNull(json, 'sizeBytes') ?? jsonIntOrNull(json, 'size'),
      modifiedAt: rawMod != null ? DateTime.tryParse(rawMod) : null,
      mimeType: jsonStrOrNull(json, 'mimeType', trim: false),
      contentUrl: jsonStrOrNull(json, 'contentUrl', trim: false),
      displayPath: jsonStrOrNull(json, 'displayPath', trim: false),
      neuronUri: jsonStrOrNull(json, 'neuronUri', trim: false),
      parentId: jsonStrOrNull(json, 'parentId', trim: false),
      flags: List.unmodifiable(flags),
    );
  }

  final String id;
  final String name;
  final String kind;
  final String connection;
  final int? sizeBytes;
  final DateTime? modifiedAt;
  final String? mimeType;
  final String? contentUrl;
  final String? displayPath;
  final String? neuronUri;
  final String? parentId;
  final List<String> flags;

  bool get isFolder => kind == 'folder' || kind == 'directory';

  String get extension {
    if (isFolder) return '';
    final dot = name.lastIndexOf('.');
    if (dot <= 0 || dot == name.length - 1) return '';
    return name.substring(dot + 1).toLowerCase();
  }

  String get typeLabel {
    if (isFolder) return 'Folder';
    final ext = extension;
    if (ext.isEmpty) return 'File';
    return ext.toUpperCase();
  }

  String get resolvedNeuronUri =>
      neuronUri ?? 'neuron://storage/$connection/$id';
}

/// Paginated directory listing returned by `Browse(...)`.
final class DirectoryPageDto {
  const DirectoryPageDto({
    required this.connection,
    this.folderId,
    this.breadcrumbs = const [],
    this.items = const [],
    this.nextCursor,
    this.uploadTicketBaseUrl,
    this.error,
  });

  factory DirectoryPageDto.fromJson(Map<String, dynamic> json) {
    final connection = jsonStr(json, 'connection', trim: false);
    return DirectoryPageDto(
      connection: connection,
      folderId: jsonStrOrNull(json, 'folderId', trim: false),
      breadcrumbs: [
        for (final b in jsonMapList(json, 'breadcrumbs'))
          BreadcrumbDto.fromJson(b),
      ],
      items: [
        for (final item in jsonMapList(json, 'items'))
          FileItemDto.fromJson(item, fallbackConnection: connection),
      ],
      nextCursor: jsonStrOrNull(json, 'nextCursor', trim: false),
      uploadTicketBaseUrl: jsonStrOrNull(
        json,
        'uploadTicketBaseUrl',
        trim: false,
      ),
      error: jsonStrOrNull(json, 'error', trim: false),
    );
  }

  final String connection;
  final String? folderId;
  final List<BreadcrumbDto> breadcrumbs;
  final List<FileItemDto> items;
  final String? nextCursor;
  final String? uploadTicketBaseUrl;
  final String? error;
}

/// Search results for a single storage location.
final class SearchGroupDto {
  const SearchGroupDto({
    required this.connection,
    required this.label,
    this.items = const [],
    this.failed = false,
    this.bounded = false,
    this.cursor,
  });

  factory SearchGroupDto.fromJson(Map<String, dynamic> json) {
    final connection = jsonStr(json, 'connection', trim: false);
    return SearchGroupDto(
      connection: connection,
      label: jsonStr(json, 'label', trim: false),
      items: [
        for (final item in jsonMapList(json, 'items'))
          FileItemDto.fromJson(item, fallbackConnection: connection),
      ],
      failed: jsonBool(json, 'failed'),
      bounded: jsonBool(json, 'bounded'),
      cursor: jsonStrOrNull(json, 'cursor', trim: false),
    );
  }

  final String connection;
  final String label;
  final List<FileItemDto> items;
  final bool failed;
  final bool bounded;
  final String? cursor;
}

/// Grouped search results returned by `Search(...)`.
final class SearchResultsDto {
  const SearchResultsDto({required this.query, this.groups = const []});

  factory SearchResultsDto.fromJson(Map<String, dynamic> json) =>
      SearchResultsDto(
        query: jsonStr(json, 'query', trim: false),
        groups: [
          for (final g in jsonMapList(json, 'groups'))
            SearchGroupDto.fromJson(g),
        ],
      );

  final String query;
  final List<SearchGroupDto> groups;

  int get totalItems => groups.fold(0, (sum, g) => sum + g.items.length);
}

/// File preview payload returned by `Preview(...)`.
final class FilePreviewDto {
  const FilePreviewDto({
    required this.connection,
    required this.itemId,
    required this.name,
    required this.kind,
    this.textContent,
    this.editable = false,
    this.contentUrl,
    this.note,
  });

  factory FilePreviewDto.fromJson(Map<String, dynamic> json) => FilePreviewDto(
    connection: jsonStr(json, 'connection', trim: false),
    itemId: jsonStr(json, 'itemId', trim: false),
    name: jsonStr(json, 'name', trim: false),
    kind: jsonStr(json, 'kind', trim: false).toLowerCase(),
    textContent: jsonStrOrNull(json, 'textContent', trim: false),
    editable: jsonBool(json, 'editable'),
    contentUrl: jsonStrOrNull(json, 'contentUrl', trim: false),
    note: jsonStrOrNull(json, 'note', trim: false),
  );

  final String connection;
  final String itemId;
  final String name;
  final String kind;
  final String? textContent;
  final bool editable;
  final String? contentUrl;
  final String? note;

  bool get isImage =>
      kind == 'image' ||
      name.toLowerCase().endsWith('.png') ||
      name.toLowerCase().endsWith('.jpg') ||
      name.toLowerCase().endsWith('.jpeg') ||
      name.toLowerCase().endsWith('.gif') ||
      name.toLowerCase().endsWith('.webp');
}

/// Long-running file operation status returned by `ListOperations()`.
final class OperationStatusDto {
  const OperationStatusDto({
    required this.id,
    required this.label,
    this.fraction = 0.0,
    this.done = false,
    this.failed = false,
    this.status = '',
  });

  factory OperationStatusDto.fromJson(Map<String, dynamic> json) =>
      OperationStatusDto(
        id: jsonStr(json, 'id', trim: false),
        label: jsonStr(json, 'label', trim: false),
        fraction: jsonDouble(json, 'fraction').clamp(0.0, 1.0),
        done: jsonBool(json, 'done'),
        failed: jsonBool(json, 'failed'),
        status: jsonStr(json, 'status', trim: false),
      );

  final String id;
  final String label;
  final double fraction;
  final bool done;
  final bool failed;
  final String status;

  bool get isActive => !done && !failed;
}

/// Injectable transport contract for the native Files workspace.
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

/// Live [FilesBrowserClient] backed by [BrainSessionController].
final class BrainFilesBrowserClient implements FilesBrowserClient {
  BrainFilesBrowserClient({required this.session, this.httpClient});

  static const String neuronContract = FilesBrowserRpc.contract;
  static const String neuronKey = FilesBrowserRpc.key;

  final BrainSessionController session;
  final http.Client? httpClient;

  late final FilesBrowserRpc _rpc = FilesBrowserRpc(session.callNeuron);

  Future<void> _callVoid(Future<Map<String, dynamic>?> call) =>
      call.then((_) {});

  @override
  Future<List<StorageSummaryDto>> listStorages() async {
    final res = await _rpc.listStorages();
    if (res == null) return const [];
    final raw =
        pickJson(res, 'value') ??
        pickJson(res, 'storages') ??
        pickJson(res, 'items') ??
        pickJson(res, 'result');
    if (raw is List) {
      return [
        for (final item in raw)
          if (item is Map)
            StorageSummaryDto.fromJson(Map<String, dynamic>.from(item)),
      ];
    }
    return const [];
  }

  @override
  Future<DirectoryPageDto> browse({
    required String connection,
    String? folderId,
    String? cursor,
    int pageSize = 100,
  }) async {
    final res = await _rpc.browse(
      connection,
      folderId: folderId,
      cursor: cursor,
      pageSize: pageSize,
    );
    return res == null
        ? DirectoryPageDto(connection: connection, folderId: folderId)
        : DirectoryPageDto.fromJson(res);
  }

  @override
  Future<SearchResultsDto> search({
    required String query,
    String? connection,
    String? withinFolderId,
    bool everywhere = false,
  }) async {
    final res = await _rpc.search(
      query,
      connection: connection,
      withinFolderId: withinFolderId,
      everywhere: everywhere,
    );
    return res == null
        ? SearchResultsDto(query: query)
        : SearchResultsDto.fromJson(res);
  }

  @override
  Future<FilePreviewDto> preview({
    required String connection,
    required String itemId,
  }) async {
    final res = await _rpc.preview(connection, itemId);
    return res == null
        ? FilePreviewDto(
            connection: connection,
            itemId: itemId,
            name: itemId,
            kind: 'binary',
            note: 'Preview unavailable.',
          )
        : FilePreviewDto.fromJson(res);
  }

  @override
  Future<List<OperationStatusDto>> listOperations() async {
    final res = await _rpc.listOperations();
    if (res == null) return const [];
    final raw =
        pickJson(res, 'value') ??
        pickJson(res, 'operations') ??
        pickJson(res, 'items') ??
        pickJson(res, 'result');
    if (raw is List) {
      return [
        for (final item in raw)
          if (item is Map)
            OperationStatusDto.fromJson(Map<String, dynamic>.from(item)),
      ];
    }
    return const [];
  }

  static int _conflictPolicyCode(String conflict) =>
      switch (conflict.toLowerCase()) {
        'rename' => 1,
        'overwrite' => 2,
        _ => 0,
      };

  @override
  Future<void> createFolder({
    required String connection,
    String? parentFolderId,
    required String name,
  }) => _callVoid(_rpc.createFolder(connection, parentFolderId ?? '', name));

  @override
  Future<void> writeText({
    required String connection,
    String? parentFolderId,
    required String name,
    required String content,
    String conflict = 'fail',
  }) => _callVoid(
    _rpc.writeTextFile(
      connection,
      parentFolderId ?? '',
      name,
      content,
      conflict: _conflictPolicyCode(conflict),
    ),
  );

  @override
  Future<void> rename({
    required String connection,
    required String itemId,
    required String newName,
  }) => _callVoid(_rpc.rename(connection, itemId, newName));

  @override
  Future<void> transfer({
    required String sourceConnection,
    required String sourceItemId,
    required String destConnection,
    String? destFolderId,
    required bool isMove,
    String conflict = 'fail',
  }) => _callVoid(
    _rpc.transfer(
      sourceConnection,
      sourceItemId,
      destConnection,
      destFolderId ?? '',
      isMove,
      conflict: _conflictPolicyCode(conflict),
    ),
  );

  @override
  Future<void> trash({required String connection, required String itemId}) =>
      _callVoid(_rpc.trash(connection, itemId));

  @override
  Future<void> cancelOperation(String operationId) =>
      _callVoid(_rpc.cancelOperation(operationId));

  @override
  Future<Uint8List?> downloadBytes(String contentUrl) async {
    final fetcher = session.fetchAttachment;
    if (fetcher != null) {
      return fetcher(contentUrl);
    }
    return null;
  }

  Uri _resolveUri(String rawUrl, {Uri? fallbackBase}) {
    final parsed = Uri.parse(rawUrl);
    if (parsed.hasScheme) return parsed;
    final base = session.client?.baseUri ?? fallbackBase;
    return base != null ? base.resolve(rawUrl) : parsed;
  }

  @override
  Future<void> uploadBytes({
    required String uploadTicketBaseUrl,
    required String name,
    required Uint8List bytes,
    String? mimeType,
  }) async {
    final sep = uploadTicketBaseUrl.contains('?') ? '&' : '?';
    final rawTicketTarget =
        '$uploadTicketBaseUrl${sep}name=${Uri.encodeQueryComponent(name)}';
    final ticketUri = _resolveUri(rawTicketTarget);

    final injectedClient = httpClient;
    final sessionHttpClient = session.client?.httpClient;
    final client = injectedClient ?? sessionHttpClient ?? http.Client();
    final ownsClient = injectedClient == null && sessionHttpClient == null;
    try {
      // Step 1: Request an authenticated upload ticket.
      final ticketResponse = await client.post(ticketUri);
      if (ticketResponse.statusCode < 200 || ticketResponse.statusCode >= 300) {
        final detail = ticketResponse.body.trim();
        throw StateError(
          detail.isEmpty
              ? 'Upload ticket request failed (${ticketResponse.statusCode}).'
              : 'Upload ticket request failed (${ticketResponse.statusCode}): $detail',
        );
      }

      // Step 2: Parse the ticket response ({ "ticket": "...", "url": "..." }).
      final Object? decoded;
      try {
        decoded = jsonDecode(ticketResponse.body);
      } on FormatException catch (e) {
        throw StateError('Invalid upload ticket response: ${e.message}');
      }
      if (decoded is! Map) {
        throw StateError(
          'Invalid upload ticket response: expected JSON object.',
        );
      }
      final ticketMap = Map<String, dynamic>.from(decoded);
      final rawUploadUrl = jsonStrOrNull(ticketMap, 'url', trim: false);
      if (rawUploadUrl == null) {
        throw StateError('Upload ticket response missing upload url.');
      }
      final uploadUri = _resolveUri(
        rawUploadUrl,
        fallbackBase: ticketUri.hasScheme ? ticketUri : null,
      );

      // Step 3: PUT raw file bytes to the ticketed content URL.
      final putResponse = await client.put(
        uploadUri,
        headers: {
          'content-type': (mimeType != null && mimeType.isNotEmpty)
              ? mimeType
              : 'application/octet-stream',
        },
        body: bytes,
      );
      if (putResponse.statusCode == 409) {
        String? planId;
        try {
          final body = jsonDecode(putResponse.body);
          if (body is Map) {
            planId = jsonStrOrNull(
              Map<String, dynamic>.from(body),
              'planId',
              trim: false,
            );
          }
        } on FormatException {
          // Non-JSON conflict body; fall back to generic conflict message.
        }
        throw StateError(
          planId != null
              ? 'Upload conflict (409): overwrite requires approval (planId: $planId).'
              : 'Upload conflict (409): file already exists.',
        );
      }
      if (putResponse.statusCode < 200 || putResponse.statusCode >= 300) {
        final detail = putResponse.body.trim();
        throw StateError(
          detail.isEmpty
              ? 'Upload failed (${putResponse.statusCode}).'
              : 'Upload failed (${putResponse.statusCode}): $detail',
        );
      }
    } finally {
      if (ownsClient) client.close();
    }
  }

  @override
  Stream<Map<String, dynamic>> watchChanges() => session.watchSignal(
    FilesBrowserRpc.contract,
    FilesBrowserRpc.key,
    'files.changed',
  );
}
