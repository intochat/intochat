import 'package:flutter/services.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../core/host_environment.dart';

/// Launches [url] on standard desktop OSes, or copies it into the confined
/// `mlock()`ed Sovereign clipboard without spawning `xdg-open` when running
/// on bare-metal Sovereign OS (#932).
Future<bool> launchWebUrl(Uri url) async {
  if (IntoChatOSHostEnv.isSovereignBareMetal()) {
    await Clipboard.setData(ClipboardData(text: url.toString()));
    return true;
  }
  return launchUrl(url, mode: LaunchMode.externalApplication);
}
