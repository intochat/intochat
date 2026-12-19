import 'media_device_preferences_io.dart'
    if (dart.library.js_interop) 'media_device_preferences_web.dart'
    as platform_store;

class MediaDevicePreferences {
  const MediaDevicePreferences({
    this.audioInputId,
    this.audioOutputId,
    this.videoInputId,
  });

  final String? audioInputId;
  final String? audioOutputId;
  final String? videoInputId;

  MediaDevicePreferences copyWith({
    String? audioInputId,
    String? audioOutputId,
    String? videoInputId,
  }) => MediaDevicePreferences(
    audioInputId: audioInputId ?? this.audioInputId,
    audioOutputId: audioOutputId ?? this.audioOutputId,
    videoInputId: videoInputId ?? this.videoInputId,
  );

  Map<String, Object?> toJson() => <String, Object?>{
    'audioInputId': audioInputId,
    'audioOutputId': audioOutputId,
    'videoInputId': videoInputId,
  };

  factory MediaDevicePreferences.fromJson(Map<String, Object?> json) =>
      MediaDevicePreferences(
        audioInputId: _nonEmpty(json['audioInputId']),
        audioOutputId: _nonEmpty(json['audioOutputId']),
        videoInputId: _nonEmpty(json['videoInputId']),
      );

  static String? _nonEmpty(Object? raw) {
    if (raw is! String) return null;
    final trimmed = raw.trim();
    return trimmed.isEmpty ? null : trimmed;
  }
}

abstract interface class MediaDevicePreferencesStore {
  Future<MediaDevicePreferences> load();
  Future<void> save(MediaDevicePreferences preferences);
}

MediaDevicePreferencesStore createDefaultMediaDevicePreferencesStore() =>
    platform_store.createPlatformMediaDevicePreferencesStore();
