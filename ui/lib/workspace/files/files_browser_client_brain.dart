part of 'files_browser_client.dart';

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
      final ticketResponse = await client.post(ticketUri);
      if (ticketResponse.statusCode < 200 || ticketResponse.statusCode >= 300) {
        final detail = ticketResponse.body.trim();
        throw StateError(
          detail.isEmpty
              ? 'Upload ticket request failed (${ticketResponse.statusCode}).'
              : 'Upload ticket request failed (${ticketResponse.statusCode}): $detail',
        );
      }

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
          planId = null;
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
