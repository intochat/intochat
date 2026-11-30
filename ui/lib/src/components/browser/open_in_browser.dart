import 'open_in_browser_io.dart'
    if (dart.library.js_interop) 'open_in_browser_web.dart'
    as platform;

/// Whether [url] is one the person's browser may open: an absolute http(s)
/// address with a host and without credentials.
bool isOpenableWebUrl(Uri url) =>
    (url.isScheme('https') || url.isScheme('http')) &&
    url.host.isNotEmpty &&
    url.userInfo.isEmpty;

/// Opens a web address in the person's own browser (a new tab on the web).
/// Returns false when the address is not openable or the browser did not open.
Future<bool> openInBrowser(String raw) async {
  final url = Uri.tryParse(raw.trim());
  if (url == null || !isOpenableWebUrl(url)) {
    return false;
  }
  return platform.launchWebUrl(url);
}

/// [openInBrowser] for callers that report failure: throws [ArgumentError] for
/// an address that is not openable and [StateError] when the browser did not
/// open.
Future<void> openExternalUrl(Uri url) async {
  if (!isOpenableWebUrl(url)) {
    throw ArgumentError('Only web URLs can be opened.');
  }
  if (!await platform.launchWebUrl(url)) {
    throw StateError('The browser could not be opened.');
  }
}
