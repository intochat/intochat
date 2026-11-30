import 'package:web/web.dart' as web;

// "noopener" makes window.open return null even when the tab opens, so a web
// launch reports success once the request is made.
Future<bool> launchWebUrl(Uri url) async {
  web.window.open(url.toString(), '_blank', 'noopener,noreferrer');
  return true;
}
