import 'package:flutter/foundation.dart';

import 'package:intochat_os_flutter_shell/runtime/commands/result.dart';

typedef CommandAction0<T> = Future<Result<T>> Function();
typedef CommandAction1<T, A> = Future<Result<T>> Function(A argument);

abstract class Command<T> extends ChangeNotifier {
  bool _running = false;
  Result<T>? _result;

  bool get running => _running;
  Result<T>? get result => _result;
  bool get completed => _result is Ok<T>;
  bool get hasError => _result is Err<T>;
  Object? get error => _result?.errorOrNull;

  void clearResult() {
    _result = null;
    notifyListeners();
  }

  @protected
  Future<void> run(CommandAction0<T> action) async {
    if (_running) return;
    _running = true;
    _result = null;
    notifyListeners();
    try {
      _result = await action();
    } catch (error, stackTrace) {
      _result = Result.err(error, stackTrace);
    } finally {
      _running = false;
      notifyListeners();
    }
  }
}

final class Command0<T> extends Command<T> {
  Command0(this._action);

  final CommandAction0<T> _action;

  Future<void> execute() => run(_action);
}

final class Command1<T, A> extends Command<T> {
  Command1(this._action);

  final CommandAction1<T, A> _action;

  Future<void> execute(A argument) => run(() => _action(argument));
}
