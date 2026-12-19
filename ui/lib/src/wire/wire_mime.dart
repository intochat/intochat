/// Pure media-type and file-extension mappings for wire attachments and voice clips.
library;

enum WireAttachmentKind { image, file, voiceNote }

WireAttachmentKind parseAttachmentKind(String? raw) =>
    switch (raw?.trim().toLowerCase()) {
      'voice-note' => WireAttachmentKind.voiceNote,
      'image' => WireAttachmentKind.image,
      _ => WireAttachmentKind.file,
    };

/// The media type a picked file is uploaded as, from its extension.
String mediaTypeForFileName(String name) {
  final dot = name.lastIndexOf('.');
  final ext = dot < 0 ? '' : name.substring(dot + 1).toLowerCase();
  return switch (ext) {
    'png' => 'image/png',
    'jpg' || 'jpeg' => 'image/jpeg',
    'gif' => 'image/gif',
    'webp' => 'image/webp',
    'pdf' => 'application/pdf',
    'md' || 'markdown' || 'mdx' => 'text/markdown',
    'csv' || 'tsv' => 'text/csv',
    'json' || 'jsonl' || 'arb' => 'application/json',
    'yaml' || 'yml' => 'application/x-yaml',
    'txt' ||
    'log' ||
    'cs' ||
    'dart' ||
    'ts' ||
    'tsx' ||
    'py' ||
    'rb' ||
    'go' ||
    'rs' ||
    'java' ||
    'kt' ||
    'swift' ||
    'c' ||
    'h' ||
    'cpp' ||
    'hpp' ||
    'sql' ||
    'toml' ||
    'ini' ||
    'cfg' ||
    'env' ||
    'feature' ||
    'proto' => 'text/plain',
    'wav' => 'audio/wav',
    'mp3' => 'audio/mpeg',
    'ogg' || 'oga' || 'opus' => 'audio/ogg',
    'm4a' || 'mp4' => 'audio/mp4',
    'webm' => 'audio/webm',
    'sqlite' || 'sqlite3' || 'db' => 'application/vnd.sqlite3',
    _ => 'application/octet-stream',
  };
}

String audioExtensionForMime(String mimeType) {
  final normalized = mimeType.split(';').first.trim().toLowerCase();
  return switch (normalized) {
    'audio/webm' => '.webm',
    'audio/ogg' || 'audio/opus' => '.ogg',
    'audio/mp4' || 'audio/x-m4a' => '.m4a',
    'audio/mpeg' || 'audio/mp3' => '.mp3',
    _ => '.wav',
  };
}
