part of 'files_browser_client.dart';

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
