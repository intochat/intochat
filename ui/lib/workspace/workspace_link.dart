import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

WorkspaceAppActivation? workspaceLinkActivation(Uri? location) {
  if (location == null) return null;
  final route = location.fragment.startsWith('/')
      ? Uri.tryParse(location.fragment)
      : location;
  if (route == null || route.path != '/open') return null;
  for (final key in const ['application', 'input', 'publisher', 'release']) {
    if ((route.queryParametersAll[key]?.length ?? 0) > 1) return null;
  }
  final application = route.queryParameters['application'];
  if (application == null) return null;
  final input = route.queryParameters['input'] ?? '';
  if (input.length > 2048) return null;
  final publisher = route.queryParameters['publisher'];
  final release = route.queryParameters['release'];
  if (publisher == null) {
    if (release != null) return null;
    if (!RegExp(r'^[a-z0-9][a-z0-9-]{0,79}$').hasMatch(application)) {
      return null;
    }
    return WorkspaceAppActivation(
      application: application,
      operation: 'open',
      input: input,
      hasNavigationPayload: input.trim().isNotEmpty,
    );
  }
  final name = RegExp(r'^[a-z][a-z0-9_-]{0,63}$');
  if (!name.hasMatch(publisher) || !name.hasMatch(application)) return null;
  if (release != null &&
      !RegExp(r'^[0-9]{1,9}\.[0-9]{1,9}\.[0-9]{1,9}$').hasMatch(release)) {
    return null;
  }
  return WorkspaceAppActivation(
    application: 'apps',
    operation: 'open',
    input: 'app:$publisher/$application${release == null ? '' : '@$release'}',
    hasNavigationPayload: true,
  );
}

String? callInviteCodeFromUri(Uri? location) {
  if (location == null) return null;
  if (location.fragment.startsWith('/join/')) {
    final fragRoute = Uri.tryParse(location.fragment);
    if (fragRoute != null) {
      final fragCode = _extractJoinCode(fragRoute.path);
      if (fragCode != null) return fragCode;
    }
  }
  return _extractJoinCode(location.path);
}

final RegExp _validJoinCodePattern = RegExp(r'^[A-Za-z0-9._~-]{3,200}$');

final RegExp _inviteCodeShape = RegExp(
  r'^[A-Za-z0-9._:-]{1,128}~[A-Za-z0-9._-]{1,128}\.[a-f0-9]{4,64}$',
);

String? callInviteCodeFromInput(String? raw) {
  final input = raw?.trim();
  if (input == null || input.isEmpty) return null;
  if (callInviteCodeFromUri(Uri.tryParse(input)) case final code?) {
    return code;
  }
  return _inviteCodeShape.hasMatch(input) ? input : null;
}

String? _extractJoinCode(String path) {
  if (!path.startsWith('/join/')) return null;
  final code = path.substring('/join/'.length).replaceAll('/', '').trim();
  return _validJoinCodePattern.hasMatch(code) ? code : null;
}

Map<String, dynamic>? workspaceLink(Uri? location) =>
    workspaceLinkActivation(location)?.toWireMap();
