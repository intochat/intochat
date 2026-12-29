import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

sealed class UiV18Node extends UiNode {
  const UiV18Node();
}

final class ProviderModelPickerUiNode extends UiV18Node {
  const ProviderModelPickerUiNode({
    required this.key,
    required this.providers,
    required this.models,
    this.selectedProviderId,
    this.activeModelId,
    this.searchQuery,
    this.onSelectModel,
    this.onManageProviders,
    this.onClose,
  });

  final String key;
  final List<Map<String, dynamic>> providers;
  final List<Map<String, dynamic>> models;
  final String? selectedProviderId, activeModelId, searchQuery;
  final UiCommand? onSelectModel, onManageProviders, onClose;
}

final class TurnActivityUiNode extends UiV18Node {
  const TurnActivityUiNode({
    required this.key,
    this.thinkingText,
    this.thinkingDurationMs,
    this.steps = const [],
    this.streaming = false,
  });

  final String key;
  final String? thinkingText;
  final int? thinkingDurationMs;
  final List<Map<String, dynamic>> steps;
  final bool streaming;
}

final class ImageGalleryCardUiNode extends UiV18Node {
  const ImageGalleryCardUiNode({
    required this.key,
    required this.images,
    this.caption,
    this.onOpenLightbox,
  });

  final String key;
  final List<Map<String, dynamic>> images;
  final String? caption;
  final UiCommand? onOpenLightbox;
}

final class VideoCardUiNode extends UiV18Node {
  const VideoCardUiNode({
    required this.key,
    required this.title,
    this.url,
    this.durationLabel,
    this.posterUrl,
    this.onOpenInFilmCraft,
  });

  final String key, title;
  final String? url, durationLabel, posterUrl;
  final UiCommand? onOpenInFilmCraft;
}

final class EmbeddedAppCardUiNode extends UiV18Node {
  const EmbeddedAppCardUiNode({
    required this.key,
    required this.appId,
    required this.title,
    this.appKind = 'artcraft',
    this.subtitle,
    this.resourceUri,
    this.embedUrl,
    this.maxHeight = 400,
    this.interactiveByDefault = true,
    this.onExpand,
    this.onOpenFull,
    this.content,
  });

  final String key, appId, title, appKind;
  final String? subtitle, resourceUri, embedUrl;
  final double maxHeight;
  final bool interactiveByDefault;
  final UiCommand? onExpand, onOpenFull;
  final UiNode? content;
}
