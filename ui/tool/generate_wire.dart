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
  final protoFile = File('../src/IntoChat.OS.Kernel/Platform/neurons.proto');
  final pbFile = File('lib/src/generated/neurons.pb.dart');
  final grpcFile = File('lib/src/generated/neurons.pbgrpc.dart');
  final wireBarrel = File('lib/src/wire/wire.dart');

  for (final file in [protoFile, pbFile, grpcFile, wireBarrel]) {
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
  _verifyWireExports(wireBarrel, errors);
  return errors;
}

void _verifyRpcs(String protoText, String grpcText, List<String> errors) {
  final rpcPattern = RegExp(r'^\s*rpc\s+(\w+)\s*\(', multiLine: true);
  final rpcs = rpcPattern
      .allMatches(protoText)
      .map((m) => m.group(1)!)
      .toList();
  if (rpcs.length < 6) {
    errors.add('Expected at least 6 RPCs in neurons.proto, found ${rpcs.length}.');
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

void _verifyWireExports(File wireBarrel, List<String> errors) {
  final exportPattern = RegExp(r"""^\s*export\s+'([^']+)';""", multiLine: true);
  final barrelDir = wireBarrel.parent;
  for (final match in exportPattern.allMatches(wireBarrel.readAsStringSync())) {
    final relativePath = match.group(1)!;
    final target = File('${barrelDir.path}/$relativePath');
    if (!target.existsSync()) {
      errors.add('Missing wire export target: ${target.path}');
    }
  }
}
