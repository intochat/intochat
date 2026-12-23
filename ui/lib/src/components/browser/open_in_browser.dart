import 'package:url_launcher/url_launcher.dart';

bool isOpenableWebUrl(Uri url) =>
    (url.isScheme('https') || url.isScheme('http')) &&
    url.host.isNotEmpty &&
    url.userInfo.isEmpty;

Future<bool> openInBrowser(String raw) async {
  final url = Uri.tryParse(raw.trim());
  if (url == null || !isOpenableWebUrl(url)) {
    return false;
  }
  return launchUrl(
    url,
    mode: LaunchMode.externalApplication,
    webOnlyWindowName: '_blank',
  );
}

Future<void> openExternalUrl(Uri url) async {
  if (!isOpenableWebUrl(url)) {
    throw ArgumentError('Only web URLs can be opened.');
  }
  final launched = await launchUrl(
    url,
    mode: LaunchMode.externalApplication,
    webOnlyWindowName: '_blank',
  );
  if (!launched) {
    throw StateError('The browser could not be opened.');
  }
}
