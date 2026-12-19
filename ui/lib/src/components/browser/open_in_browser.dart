import 'open_in_browser_io.dart'
    if (dart.library.js_interop) 'open_in_browser_web.dart'
    as platform;

bool isOpenableWebUrl(Uri url) =>
    (url.isScheme('https') || url.isScheme('http')) &&
    url.host.isNotEmpty &&
    url.userInfo.isEmpty;

Future<bool> openInBrowser(String raw) async {
  final url = Uri.tryParse(raw.trim());
  if (url == null || !isOpenableWebUrl(url)) {
    return false;
  }
  return platform.launchWebUrl(url);
}

Future<void> openExternalUrl(Uri url) async {
  if (!isOpenableWebUrl(url)) {
    throw ArgumentError('Only web URLs can be opened.');
  }
  if (!await platform.launchWebUrl(url)) {
    throw StateError('The browser could not be opened.');
  }
}
