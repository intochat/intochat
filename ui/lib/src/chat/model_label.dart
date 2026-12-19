import '../wire/wire.dart';

String modelLabel(String modelId, Map<String, String> cardNames) {
  final deviceRef = parseDeviceModelId(modelId);
  if (deviceRef != null) {
    final friendly = cardNames[deviceRef.modelId] ?? deviceRef.modelId;
    return '$friendly · ${deviceRef.device}';
  }
  return cardNames[modelId] ?? modelId;
}
