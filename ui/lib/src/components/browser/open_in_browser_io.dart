import 'package:url_launcher/url_launcher.dart';

Future<bool> launchWebUrl(Uri url) =>
    launchUrl(url, mode: LaunchMode.externalApplication);
