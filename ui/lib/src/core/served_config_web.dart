import 'dart:convert';

import 'package:http/http.dart' as http;

Future<Map<String, String>?> fetchServedConfig(http.Client? client) async {
  final effective = client ?? http.Client();
  try {
    final response = await effective.get(Uri.base.resolve('config.json'));
    if (response.statusCode != 200) {
      return null;
    }
    final decoded = jsonDecode(response.body);
    if (decoded is! Map) {
      return null;
    }
    return decoded.map((key, value) => MapEntry('$key', '$value'));
  } catch (_) {
    return null;
  } finally {
    if (client == null) {
      effective.close();
    }
  }
}
