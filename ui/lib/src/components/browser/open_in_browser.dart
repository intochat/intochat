import 'package:url_launcher/url_launcher.dart';

/// Opens a web address in the person's own browser (a new tab on the web).
/// Only absolute http(s) addresses without credentials are opened.
Future<bool> openInBrowser(String raw) async {
  final url = Uri.tryParse(raw.trim());
  if (url == null ||
      (!url.isScheme('https') && !url.isScheme('http')) ||
      url.host.isEmpty ||
      url.userInfo.isNotEmpty) {
    return false;
  }
  return launchUrl(
    url,
    mode: LaunchMode.externalApplication,
    webOnlyWindowName: '_blank',
  );
}
