import 'dart:convert';

final class BasicCredentials {
  const BasicCredentials({required this.username, required this.password});

  final String username;
  final String password;

  String get authorizationHeader =>
      'Basic ${base64.encode(utf8.encode('$username:$password'))}';

  @override
  bool operator ==(Object other) =>
      other is BasicCredentials &&
      other.username == username &&
      other.password == password;

  @override
  int get hashCode => Object.hash(username, password);
}
