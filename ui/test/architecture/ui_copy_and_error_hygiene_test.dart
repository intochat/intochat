import 'dart:io';

import 'package:flutter_test/flutter_test.dart';

void main() {
  test('ui/lib enforces plain main-screen copy, pure controls boundary, and prevents raw error leaks', () {
    final violations = <String>[];

    // Banned main-screen jargon from design/DESIGN.md §1 (Principles 4 & 6)
    // and §4 (UI Voice & Copy Guidelines).
    final bannedMainScreenPatterns = <({String label, RegExp regex})>[
      (
        label: 'banned jargon "Sovereign Mesh"',
        regex: RegExp(r'\bSovereign Mesh\b', caseSensitive: false),
      ),
      (
        label: 'banned jargon "zero-trust Mesh"',
        regex: RegExp(r'\bzero-trust Mesh\b', caseSensitive: false),
      ),
      (
        label: 'banned jargon "signed LAN beacons"',
        regex: RegExp(r'\bsigned LAN beacons?\b', caseSensitive: false),
      ),
      (
        label: 'banned jargon "RTX D3cold"',
        regex: RegExp(r'\bRTX D3cold\b', caseSensitive: false),
      ),
      (
        label: 'banned jargon "Copy Neuron URI"',
        regex: RegExp(r'\bCopy Neuron URI\b', caseSensitive: false),
      ),
      (
        label: 'banned jargon "Scan mDNS"',
        regex: RegExp(r'\bScan mDNS\b', caseSensitive: false),
      ),
      (
        label: 'banned word "agent" in main-screen copy',
        regex: RegExp(
          r'''['"][^'"]*\b(?:people and agents|specialist agents?)\b[^'"]*['"]''',
          caseSensitive: false,
        ),
      ),
      (
        label: 'ASCII menu path arrow "->" instead of "›"',
        regex: RegExp(r'''['"][^'"]*Settings\s*->\s*[^'"]*['"]'''),
      ),
    ];

    // Raw exception interpolation / .toString() leaks into UI-facing error
    // properties or error strings.
    final rawErrorLeakPatterns = <({String label, RegExp regex})>[
      (
        label: r'raw exception interpolation ($e / $err / $error) in UI error string',
        regex: RegExp(
          r'''(?:error|message|body|subtitle|warning)\s*[:=]\s*['"][^'"]*\$(?:e|err|error)\b''',
        ),
      ),
      (
        label: 'raw error.toString() passed directly to UI text/banner/error state',
        regex: RegExp(
          r'''(?:body|message|_error|_fileError)\s*[:=]\s*[a-zA-Z0-9_.]*(?:error|err)\??\.toString\(\)''',
        ),
      ),
    ];

    final grpcImportPattern = RegExp(
      r'''^\s*(?:import|export)\s+['"]package:grpc/''',
      multiLine: true,
    );

    // Files allowed to use technical AI/API-key wording per DESIGN.md §4,
    // plus low-level transport/generated code.
    bool isExemptFromCopyRules(String normPath) =>
        normPath.contains('/wire/generated/') ||
        normPath.endsWith('.g.dart') ||
        normPath.contains('ic_provider_model_picker.dart');

    bool isExemptFromErrorRules(String normPath) =>
        normPath.contains('/wire/generated/') ||
        normPath.endsWith('.g.dart') ||
        normPath.startsWith('lib/runtime/errors/') ||
        normPath.startsWith('lib/runtime/transport/');

    for (final entity in Directory('lib').listSync(recursive: true)) {
      if (entity is! File || !entity.path.endsWith('.dart')) continue;
      final norm = entity.path.replaceAll('\\', '/');
      final content = entity.readAsStringSync();

      // Pure Sovereign Ic* Control Kit boundary: zero gRPC/transport imports
      // inside lib/controls/**, and ic_*.dart naming in lib/controls/feedback/.
      if (norm.startsWith('lib/controls/')) {
        if (grpcImportPattern.hasMatch(content)) {
          violations.add('$norm (controls) illegally imports package:grpc');
        }
        if (norm.startsWith('lib/controls/feedback/')) {
          final fileName = norm.split('/').last;
          if (!fileName.startsWith('ic_')) {
            violations.add(
              '$norm violates Sovereign Ic* Control Kit naming (expected ic_*.dart)',
            );
          }
        }
      }

      final lines = content.split('\n');
      for (var i = 0; i < lines.length; i++) {
        final line = lines[i];
        final trimmed = line.trimLeft();
        if (trimmed.startsWith('//') || trimmed.startsWith('///')) continue;

        if (!isExemptFromCopyRules(norm)) {
          for (final rule in bannedMainScreenPatterns) {
            if (rule.regex.hasMatch(line)) {
              violations.add('$norm:${i + 1} has ${rule.label}');
            }
          }
        }

        if (!isExemptFromErrorRules(norm)) {
          for (final rule in rawErrorLeakPatterns) {
            if (rule.regex.hasMatch(line)) {
              violations.add('$norm:${i + 1} has ${rule.label}');
            }
          }
        }
      }
    }

    expect(violations, isEmpty, reason: violations.join('\n'));
  });
}
