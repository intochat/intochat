
bool isScreenChild(String refKind, String uri) =>
    refKind == 'child' && !uri.contains('/');

bool isChildKey(String key) =>
    key.isNotEmpty && key != '.' && key != '..' && !key.contains('/');

String appNodePath(String kind, String name) {
  if (kind == 'child') {
    final at = name.indexOf('/apps/');
    final rest = at < 0 ? '' : name.substring(at + '/apps/'.length);
    final children = rest.indexOf('/children/');
    if (children <= 0) {
      throw ArgumentError.value(name, 'name', 'not an app child');
    }
    final path = rest
        .substring(children + '/children/'.length)
        .split('/')
        .map(Uri.encodeComponent)
        .join('/');
    return '${Uri.encodeComponent(rest.substring(0, children))}/children/$path';
  }
  return 'node?${Uri(queryParameters: {'kind': kind, 'name': name}).query}';
}
