import 'package:flutter/foundation.dart';

@immutable
final class ChatModelOption {
  const ChatModelOption({
    required this.modelId,
    required this.displayName,
    required this.subtitle,
    this.isLocal = false,
    this.tags = const [],
  });

  final String modelId, displayName, subtitle;
  final bool isLocal;
  final List<String> tags;

  factory ChatModelOption.fromJson(Map<String, dynamic> json) =>
      ChatModelOption(
        modelId: (json['modelId'] ?? '').toString(),
        displayName: (json['displayName'] ?? '').toString(),
        subtitle: (json['subtitle'] ?? '').toString(),
        isLocal: json['isLocal'] == true,
        tags: [
          if (json['tags'] is List)
            for (final t in json['tags'] as List<Object?>) '$t',
        ],
      );
}

@immutable
final class ChatProviderStatus {
  const ChatProviderStatus({
    required this.providerId,
    required this.displayName,
    required this.brandAsset,
    required this.isConfigured,
    this.isLocal = false,
    this.models = const [],
    this.authMode,
    this.statusDetail,
  });

  final String providerId, displayName, brandAsset;
  final bool isConfigured, isLocal;
  final List<ChatModelOption> models;
  final String? authMode, statusDetail;

  factory ChatProviderStatus.fromJson(Map<String, dynamic> json) =>
      ChatProviderStatus(
        providerId: (json['providerId'] ?? '').toString(),
        displayName: (json['displayName'] ?? '').toString(),
        brandAsset: (json['brandAsset'] ?? '').toString(),
        isConfigured: json['isConfigured'] == true,
        isLocal: json['isLocal'] == true,
        authMode: json['authMode']?.toString(),
        statusDetail: json['statusDetail']?.toString(),
        models: [
          if (json['models'] is List)
            for (final m in json['models'] as List<Object?>)
              if (m is Map)
                ChatModelOption.fromJson(Map<String, dynamic>.from(m)),
        ],
      );
}

@immutable
final class ChatModelRoleBinding {
  const ChatModelRoleBinding({
    required this.tier,
    required this.configuredModelId,
    required this.resolvedModelId,
    required this.resolvedDisplayName,
    required this.engineLabel,
    this.isReady = false,
  });

  final String tier,
      configuredModelId,
      resolvedModelId,
      resolvedDisplayName,
      engineLabel;
  final bool isReady;

  factory ChatModelRoleBinding.fromJson(Map<String, dynamic> json) =>
      ChatModelRoleBinding(
        tier: (json['tier'] ?? 'Medium').toString(),
        configuredModelId: (json['configuredModelId'] ?? 'auto').toString(),
        resolvedModelId: (json['resolvedModelId'] ?? '').toString(),
        resolvedDisplayName: (json['resolvedDisplayName'] ?? '').toString(),
        engineLabel: (json['engineLabel'] ?? '').toString(),
        isReady: json['isReady'] == true,
      );
}

@immutable
final class ChatProviderRouterSnapshot {
  const ChatProviderRouterSnapshot({
    this.selectedModelId = 'auto',
    this.providers = defaultProviders,
    this.activeRouteSummary = '',
    this.roleBindings = const [],
    this.routingProfile = 'balanced',
  });

  final String selectedModelId;
  final List<ChatProviderStatus> providers;
  final String activeRouteSummary;
  final List<ChatModelRoleBinding> roleBindings;
  final String routingProfile;

  static const List<ChatProviderStatus> defaultProviders = [
    ChatProviderStatus(
      providerId: 'ollama',
      displayName: 'Ollama Local',
      brandAsset: 'assets/icons/brands/ollama.png',
      isConfigured: true,
      isLocal: true,
      models: [
        ChatModelOption(
          modelId: 'ollama/qwen2.5-coder',
          displayName: 'Ollama Local · qwen2.5-coder',
          subtitle: '68 tok/s · Local RTX GPU',
          isLocal: true,
        ),
      ],
    ),
    ChatProviderStatus(
      providerId: 'openrouter',
      displayName: 'OpenRouter',
      brandAsset: 'assets/icons/brands/openrouter.png',
      isConfigured: false,
      models: [
        ChatModelOption(
          modelId: 'openrouter/auto',
          displayName: 'OpenRouter Auto',
          subtitle: 'Multi-provider smart failover',
        ),
      ],
    ),
    ChatProviderStatus(
      providerId: 'google',
      displayName: 'Google Gemini',
      brandAsset: 'assets/icons/brands/google.png',
      isConfigured: false,
      models: [
        ChatModelOption(
          modelId: 'gemini-2.5-pro',
          displayName: 'Gemini Pro · High Reasoning',
          subtitle: 'Fast · Multimodal',
        ),
      ],
    ),
    ChatProviderStatus(
      providerId: 'openai',
      displayName: 'OpenAI',
      brandAsset: 'assets/icons/brands/openai.png',
      isConfigured: false,
      models: [
        ChatModelOption(
          modelId: 'gpt-4.1',
          displayName: 'GPT-4.1 · Flagship',
          subtitle: 'General reasoning & tools',
        ),
      ],
    ),
    ChatProviderStatus(
      providerId: 'anthropic',
      displayName: 'Anthropic',
      brandAsset: 'assets/icons/brands/anthropic.png',
      isConfigured: false,
      models: [
        ChatModelOption(
          modelId: 'claude-sonnet-4-6',
          displayName: 'Claude Sonnet 4.6',
          subtitle: 'Coding & synthesis',
        ),
      ],
    ),
    ChatProviderStatus(
      providerId: 'foundry',
      displayName: 'Local AI Foundry',
      brandAsset: 'assets/icons/brands/foundry.png',
      isConfigured: false,
      isLocal: true,
      models: [
        ChatModelOption(
          modelId: 'llamacpp/local',
          displayName: 'Windows AI Foundry · Phi-4 NPU',
          subtitle: 'Local NPU · Private',
          isLocal: true,
        ),
      ],
    ),
  ];

  factory ChatProviderRouterSnapshot.fromJson(Map<String, dynamic> json) {
    final rawProviders = json['providers'];
    final parsed = rawProviders is List
        ? [
            for (final p in rawProviders)
              if (p is Map)
                ChatProviderStatus.fromJson(Map<String, dynamic>.from(p)),
          ]
        : defaultProviders;
    final rawRoles = json['roleBindings'];
    final parsedRoles = rawRoles is List
        ? [
            for (final r in rawRoles)
              if (r is Map)
                ChatModelRoleBinding.fromJson(Map<String, dynamic>.from(r)),
          ]
        : const <ChatModelRoleBinding>[];
    return ChatProviderRouterSnapshot(
      selectedModelId: (json['selectedModelId'] ?? 'auto').toString(),
      providers: parsed.isEmpty ? defaultProviders : parsed,
      activeRouteSummary: (json['activeRouteSummary'] ?? '').toString(),
      roleBindings: parsedRoles,
      routingProfile: (json['routingProfile'] ?? 'balanced').toString(),
    );
  }
}

@immutable
final class ChatTaskProgressStep {
  const ChatTaskProgressStep({required this.label, required this.status});
  final String label, status;

  factory ChatTaskProgressStep.fromJson(Map<String, dynamic> json) =>
      ChatTaskProgressStep(
        label: (json['label'] ?? '').toString(),
        status: (json['status'] ?? 'pending').toString(),
      );
}

@immutable
final class ChatTaskProgress {
  const ChatTaskProgress({required this.title, required this.steps});
  final String title;
  final List<ChatTaskProgressStep> steps;

  factory ChatTaskProgress.fromJson(Map<String, dynamic> json) =>
      ChatTaskProgress(
        title: (json['title'] ?? 'Live Task Progress').toString(),
        steps: [
          if (json['steps'] is List)
            for (final s in json['steps'] as List<Object?>)
              if (s is Map)
                ChatTaskProgressStep.fromJson(Map<String, dynamic>.from(s)),
        ],
      );
}

@immutable
final class ChatHyperlinkItem {
  const ChatHyperlinkItem({
    required this.key,
    required this.label,
    this.brandAsset,
    this.appIcon,
    this.targetUri,
  });

  final String key, label;
  final String? brandAsset, appIcon, targetUri;

  factory ChatHyperlinkItem.fromJson(Map<String, dynamic> json) =>
      ChatHyperlinkItem(
        key: (json['key'] ?? '').toString(),
        label: (json['label'] ?? '').toString(),
        brandAsset: json['brandAsset']?.toString(),
        appIcon: json['appIcon']?.toString(),
        targetUri: json['targetUri']?.toString(),
      );
}

@immutable
final class ChatCardItem {
  const ChatCardItem({
    required this.cardId,
    required this.kind,
    required this.title,
    this.status = 'Pending',
    this.fields = const {},
  });

  final String cardId, kind, title, status;
  final Map<String, String> fields;

  factory ChatCardItem.fromJson(Map<String, dynamic> json) {
    final rawFields = json['fields'];
    final map = <String, String>{};
    if (rawFields is Map) {
      for (final e in rawFields.entries) {
        map['${e.key}'] = '${e.value}';
      }
    }
    return ChatCardItem(
      cardId: (json['cardId'] ?? '').toString(),
      kind: (json['kind'] ?? '').toString(),
      title: (json['title'] ?? '').toString(),
      status: (json['status'] ?? 'Pending').toString(),
      fields: map,
    );
  }
}

@immutable
final class ChatToolCallItem {
  const ChatToolCallItem({
    required this.callId,
    required this.toolName,
    required this.status,
    this.argumentsJson = '',
    this.outputPreview,
  });

  final String callId, toolName, status, argumentsJson;
  final String? outputPreview;

  factory ChatToolCallItem.fromJson(Map<String, dynamic> json) =>
      ChatToolCallItem(
        callId: (json['callId'] ?? '').toString(),
        toolName: (json['toolName'] ?? 'tool').toString(),
        status: (json['status'] ?? 'running').toString(),
        argumentsJson: (json['argumentsJson'] ?? '').toString(),
        outputPreview: json['outputPreview']?.toString(),
      );
}

@immutable
final class ChatContentBlock {
  const ChatContentBlock({
    required this.kind,
    this.title,
    this.uri,
    this.mediaType,
    this.appId,
    this.documentPath,
    this.durationLabel,
  });

  final String kind;
  final String? title, uri, mediaType, appId, documentPath, durationLabel;

  factory ChatContentBlock.fromJson(Map<String, dynamic> json) =>
      ChatContentBlock(
        kind: (json['kind'] ?? '').toString(),
        title: json['title']?.toString(),
        uri: json['uri']?.toString(),
        mediaType: json['mediaType']?.toString(),
        appId: json['appId']?.toString(),
        documentPath: json['documentPath']?.toString(),
        durationLabel: json['durationLabel']?.toString(),
      );
}

@immutable
final class ChatMessageItem {
  const ChatMessageItem({
    required this.entryId,
    required this.role,
    required this.authorName,
    required this.text,
    this.thinkingText,
    this.thinkingDurationMs,
    this.toolCalls = const [],
    this.cards = const [],
    this.blocks = const [],
    this.hyperlinks = const [],
    this.progress,
    this.modelId,
  });

  final String entryId, role, authorName, text;
  final String? thinkingText, modelId;
  final int? thinkingDurationMs;
  final List<ChatToolCallItem> toolCalls;
  final List<ChatCardItem> cards;
  final List<ChatContentBlock> blocks;
  final List<ChatHyperlinkItem> hyperlinks;
  final ChatTaskProgress? progress;

  bool get isUser => role.toLowerCase() == 'user';

  factory ChatMessageItem.fromJson(
    Map<String, dynamic> json,
  ) => ChatMessageItem(
    entryId: (json['entryId'] ?? '').toString(),
    role: (json['role'] ?? 'assistant').toString(),
    authorName: (json['authorName'] ?? 'Assistant').toString(),
    text: (json['text'] ?? '').toString(),
    thinkingText: json['thinkingText']?.toString(),
    thinkingDurationMs: json['thinkingDurationMs'] is num
        ? (json['thinkingDurationMs'] as num).toInt()
        : null,
    modelId: json['modelId']?.toString(),
    toolCalls: [
      if (json['toolCalls'] is List)
        for (final t in json['toolCalls'] as List<Object?>)
          if (t is Map) ChatToolCallItem.fromJson(Map<String, dynamic>.from(t)),
    ],
    cards: [
      if (json['cards'] is List)
        for (final c in json['cards'] as List<Object?>)
          if (c is Map) ChatCardItem.fromJson(Map<String, dynamic>.from(c)),
    ],
    blocks: [
      if (json['blocks'] is List)
        for (final b in json['blocks'] as List<Object?>)
          if (b is Map) ChatContentBlock.fromJson(Map<String, dynamic>.from(b)),
    ],
    hyperlinks: [
      if (json['hyperlinks'] is List)
        for (final h in json['hyperlinks'] as List<Object?>)
          if (h is Map)
            ChatHyperlinkItem.fromJson(Map<String, dynamic>.from(h)),
    ],
    progress: json['progress'] is Map
        ? ChatTaskProgress.fromJson(
            Map<String, dynamic>.from(json['progress'] as Map),
          )
        : null,
  );
}

@immutable
final class ChatThreadSummary {
  const ChatThreadSummary({
    required this.id,
    required this.title,
    this.lastPreview,
    this.pinned = false,
    this.archived = false,
  });

  final String id, title;
  final String? lastPreview;
  final bool pinned, archived;

  factory ChatThreadSummary.fromJson(Map<String, dynamic> json) =>
      ChatThreadSummary(
        id: (json['id'] ?? json['threadId'] ?? 'main').toString(),
        title: (json['title'] ?? 'New chat').toString(),
        lastPreview: json['lastPreview']?.toString(),
        pinned: json['pinned'] == true,
        archived: json['archived'] == true,
      );
}

@immutable
final class ChatThreadPage {
  const ChatThreadPage({
    required this.threadId,
    required this.title,
    required this.messages,
    this.revision = 0,
    this.activeRunId,
    this.activeStreamBuffer,
    this.activeThinkingBuffer,
    this.activeToolCalls = const [],
    this.activeProgress,
  });

  final String threadId, title;
  final List<ChatMessageItem> messages;
  final int revision;
  final String? activeRunId, activeStreamBuffer, activeThinkingBuffer;
  final List<ChatToolCallItem> activeToolCalls;
  final ChatTaskProgress? activeProgress;

  factory ChatThreadPage.fromJson(Map<String, dynamic> json) => ChatThreadPage(
    threadId: (json['threadId'] ?? 'main').toString(),
    title: (json['title'] ?? 'Chat').toString(),
    revision: json['revision'] is num ? (json['revision'] as num).toInt() : 0,
    activeRunId: json['activeRunId']?.toString(),
    activeStreamBuffer: json['activeStreamBuffer']?.toString(),
    activeThinkingBuffer: json['activeThinkingBuffer']?.toString(),
    messages: [
      if (json['messages'] is List)
        for (final m in json['messages'] as List<Object?>)
          if (m is Map) ChatMessageItem.fromJson(Map<String, dynamic>.from(m)),
    ],
    activeToolCalls: [
      if (json['activeToolCalls'] is List)
        for (final t in json['activeToolCalls'] as List<Object?>)
          if (t is Map) ChatToolCallItem.fromJson(Map<String, dynamic>.from(t)),
    ],
    activeProgress: json['activeProgress'] is Map
        ? ChatTaskProgress.fromJson(
            Map<String, dynamic>.from(json['activeProgress'] as Map),
          )
        : null,
  );
}
