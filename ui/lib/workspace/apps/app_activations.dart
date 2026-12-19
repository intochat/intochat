import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import 'apps_request.dart';

final class AppActivationResult {
  const AppActivationResult(this.toast, this.tone, [this.open, this.reopen]);
  final String toast;
  final UiTone tone;
  final String? open;

  final String? reopen;
}

final _target = RegExp(
  r'^(app:[a-z][a-z0-9_-]{0,63}/[a-z][a-z0-9_-]{0,63}(@\d{1,9}\.\d{1,9}\.\d{1,9})?|installed:[a-z][a-z0-9_-]{0,63})$',
);

const _failed = {
  'install': 'That app could not be installed.',
  'update': 'That app could not be updated.',
  'remove': 'That app could not be removed.',
};

Future<AppActivationResult> runAppActivation(
  Map<String, dynamic> action,
  AppsRequest request,
) async {
  final kind = action['kind'];
  final failed = AppActivationResult(
    _failed[kind] ?? _failed['install']!,
    UiTone.error,
  );
  try {
    final apps =
        '/brains/${Uri.encodeComponent(action['brainId'] as String)}/apps';
    final name = action['name'] is String ? action['name'] as String : '';
    final app = '$apps/${Uri.encodeComponent(name)}';
    switch (kind) {
      case 'install':
        final answer = await request(
          'POST',
          '$apps/install',
          Map<String, dynamic>.from(action['request'] as Map),
        );
        final installed = answer is Map ? answer['installedName'] : null;
        return installed is String
            ? AppActivationResult(
                'Installed $installed.',
                UiTone.done,
                installed,
              )
            : const AppActivationResult('Installed.', UiTone.done);
      case 'update':
        if (name.isEmpty) return failed;
        final answer = await request('POST', '$app/update', {
          if (action['consent'] case final String consent) 'consent': consent,
        });
        final manifest = answer is Map ? answer['manifest'] : null;
        final title = manifest is Map && manifest['title'] is String
            ? manifest['title'] as String
            : name;
        return AppActivationResult('Updated $title.', UiTone.done);
      case 'remove':
        if (action['confirmed'] != true) {
          return const AppActivationResult('', UiTone.neutral);
        }
        if (name.isEmpty) return failed;
        final answer = await request('DELETE', app);
        final deleted = answer is Map && answer['deleted'] is String
            ? answer['deleted'] as String
            : name;
        return AppActivationResult('Removed $deleted.', UiTone.done);
    }
  } on UiRequestException catch (error) {
    if (error.statusCode == 409 && error.status == 'needsConsent') {
      final target = action['target'];
      return AppActivationResult(
        '',
        UiTone.neutral,
        null,
        target is String && _target.hasMatch(target) ? target : null,
      );
    }
    if (error.statusCode == 403 && error.error != null) {
      return AppActivationResult(error.error!, UiTone.error);
    }
  } catch (_) {
  }
  return failed;
}

Map<String, dynamic> configurationActivation(Map<String, dynamic> action) => {
  if (action['brainId'] case final String brain) 'brainId': brain,
  'kind': 'workspace',
  'application': 'apps',
  'operation': 'open',
  'input': 'installed:${action['application']}',
};
