import 'package:flutter/services.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../src/core/host_environment.dart';

Future<bool> launchWebUrl(Uri url) async {
  if (IntoChatOSHostEnv.isSovereignBareMetal()) {
    await Clipboard.setData(ClipboardData(text: url.toString()));
    return true;
  }
  return launchUrl(url, mode: LaunchMode.externalApplication);
}
