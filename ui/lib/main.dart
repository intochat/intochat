import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:flutter/semantics.dart';
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/shell/intochat_app.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/host_env.dart';

final List<SemanticsHandle> _retainedSemantics = [];

void main([List<String> args = const []]) {
  IntoChatOSHostEnv.setCliArguments(args);
  WidgetsFlutterBinding.ensureInitialized();

  if (kIsWeb && Uri.base.queryParameters['semantics'] == 'true') {
    _retainedSemantics.add(SemanticsBinding.instance.ensureSemantics());
  }

  runApp(const IntoChatApp());
}
