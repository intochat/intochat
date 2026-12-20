part of 'files_browser_client.dart';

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
