import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/runtime/transport/host_env.dart';
import 'package:intochat_os_flutter_shell/shell/intochat_app.dart';
import 'package:intochat_os_flutter_shell/shell/web_semantics.dart';

void main([List<String> args = const []]) {
  IntoChatOSHostEnv.setCliArguments(args);
  WidgetsFlutterBinding.ensureInitialized();
  ensureWebSemantics();

  runApp(const IntoChatApp());
}
