import 'package:web/web.dart' as web;

bool openBrowserUrlWeb(String url) {
  final opened = web.window.open(url, '_blank', 'noopener,noreferrer');
  return opened != null;
}
