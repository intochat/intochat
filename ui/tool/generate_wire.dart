import 'dart:io';

void main(List<String> args) {
  final scriptDir = File.fromUri(Platform.script).parent;
  Directory.current = scriptDir.parent;

  if (args.contains('--verify')) {
    final errors = _verifyWireSync();
    if (errors.isNotEmpty) {
      for (final error in errors) {
        stderr.writeln('WIRE VERIFY FAILED: $error');
      }
      exit(1);
    }
    stdout.writeln('Wire contract verification passed.');
    return;
  }

  final result = Process.runSync('dart', [
    'run',
    'tool/generate_proto.dart',
  ], runInShell: true);
  stdout.write(result.stdout);
  stderr.write(result.stderr);
  if (result.exitCode != 0) {
    exit(result.exitCode);
  }
}

List<String> _verifyWireSync() {
  final errors = <String>[];
  final protoFile = File('../os/IntoChat.OS/Bus/Edge/neurons.proto');
  final pbFile = File('lib/wire/generated/neurons.pb.dart');
  final grpcFile = File('lib/wire/generated/neurons.pbgrpc.dart');

  for (final file in [protoFile, pbFile, grpcFile]) {
    if (!file.existsSync()) {
      errors.add('Missing required file: ${file.path}');
    }
  }
  if (errors.isNotEmpty) {
    return errors;
  }

  final protoText = protoFile.readAsStringSync();
  final pbText = pbFile.readAsStringSync();
  final grpcText = grpcFile.readAsStringSync();

  _verifyRpcs(protoText, grpcText, errors);
  _verifyMessages(protoText, pbText, errors);
  _verifyNodeDiscriminators(errors);
  _verifyDesignTokens(errors);
  return errors;
}

void _verifyDesignTokens(List<String> errors) {
  final result = Process.runSync('dart', [
    'run',
    'tool/sync_tokens.dart',
    '--verify',
  ], runInShell: true);
  if (result.exitCode != 0) {
    final msg = '${result.stderr}'.trim();
    errors.add(msg.isEmpty ? 'Design token parity verification failed.' : msg);
  }
}

void _verifyNodeDiscriminators(List<String> errors) {
  final nodeFile = File('../sdk/IntoChat.Sdk.UI/Node.cs');
  final parserDir = Directory('lib/wire/parsers');
  if (!nodeFile.existsSync()) {
    errors.add('Missing required SDUI wire file: ${nodeFile.path}');
    return;
  }
  if (!parserDir.existsSync()) {
    errors.add('Missing required SDUI parser directory: ${parserDir.path}');
    return;
  }
  final parserFiles = parserDir
      .listSync(recursive: true)
      .whereType<File>()
      .where((f) => f.path.endsWith('.dart'))
      .toList();
  if (parserFiles.length < 3) {
    errors.add(
      'Expected at least 3 parser files in ${parserDir.path}, found ${parserFiles.length}.',
    );
    return;
  }

  final csharpPattern = RegExp(
    r'\[JsonDerivedType\(typeof\([^)]+\),\s*"([^"]+)"\)\]',
  );
  final csharpKinds = csharpPattern
      .allMatches(nodeFile.readAsStringSync())
      .map((m) => m.group(1)!)
      .toSet();

  final dartPattern = RegExp(
    r"'([a-zA-Z0-9_]+)'\s*=>\s*[A-Z][a-zA-Z0-9_]*UiNode\(",
  );
  final dartKinds = <String>{};
  for (final file in parserFiles) {
    for (final m in dartPattern.allMatches(file.readAsStringSync())) {
      dartKinds.add(m.group(1)!);
    }
  }

  for (final kind in csharpKinds.difference(dartKinds)) {
    errors.add('Missing Dart parser case for C# discriminator "$kind"');
  }
  for (final kind in dartKinds.difference(csharpKinds)) {
    errors.add('Extra Dart parser case "$kind" not in Node.cs');
  }
}

void _verifyRpcs(String protoText, String grpcText, List<String> errors) {
  final rpcPattern = RegExp(r'^\s*rpc\s+(\w+)\s*\(', multiLine: true);
  final rpcs = rpcPattern
      .allMatches(protoText)
      .map((m) => m.group(1)!)
      .toList();
  if (rpcs.length < 6) {
    errors.add(
      'Expected at least 6 RPCs in neurons.proto, found ${rpcs.length}.',
    );
  }
  for (final rpc in rpcs) {
    final descriptor = "'/intochat.os.Neurons/$rpc'";
    if (!grpcText.contains(descriptor)) {
      errors.add('Missing gRPC descriptor $descriptor in neurons.pbgrpc.dart');
    }
  }
}

void _verifyMessages(String protoText, String pbText, List<String> errors) {
  final msgPattern = RegExp(r'^\s*message\s+(\w+)\s*\{', multiLine: true);
  final messages = msgPattern
      .allMatches(protoText)
      .map((m) => m.group(1)!)
      .toList();
  for (final msg in messages) {
    final decl = 'class $msg extends \$pb.GeneratedMessage';
    if (!pbText.contains(decl)) {
      errors.add('Missing generated message class $msg in neurons.pb.dart');
    }
  }
}
