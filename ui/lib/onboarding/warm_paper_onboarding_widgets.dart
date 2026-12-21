part of 'warm_paper_onboarding.dart';

enum OnboardingBrainChoice { cloudFreeSpark, subscriptionCli, localModels }

class OnboardingSubscriptionItem {
  const OnboardingSubscriptionItem({
    required this.providerId,
    required this.displayName,
    required this.detected,
    this.detail,
  });

  final String providerId;
  final String displayName;
  final bool detected;
  final String? detail;

  factory OnboardingSubscriptionItem.fromJson(
    Map<String, dynamic> json,
  ) => OnboardingSubscriptionItem(
    providerId: '${json['providerId'] ?? json['ProviderId'] ?? ''}',
    displayName:
        '${json['displayName'] ?? json['DisplayName'] ?? json['providerId'] ?? ''}',
    detected: json['detected'] == true || json['Detected'] == true,
    detail: (json['detail'] ?? json['Detail'])?.toString(),
  );
}

class OnboardingHardwareSummary {
  const OnboardingHardwareSummary({
    this.ramBytes = 0,
    this.vramBytes = 0,
    this.accelerators = const [],
    this.readinessTier = '',
    this.recommendedModelId = '',
    this.recommendedFit = '',
    this.summary = 'Hardware check ready',
  });

  final int ramBytes;
  final int vramBytes;
  final List<String> accelerators;
  final String readinessTier;
  final String recommendedModelId;
  final String recommendedFit;
  final String summary;

  bool get canRunLocal {
    final fit = recommendedFit.trim().toLowerCase();
    final tier = readinessTier.trim().toLowerCase();
    return fit != 'incompatible' && tier != 'unsupported';
  }

  String get label {
    final s = summary.trim();
    if (s.isNotEmpty) return s;
    final gb = vramBytes > 0 ? (vramBytes / (1024 * 1024 * 1024)).round() : 0;
    final parts = <String>[
      if (gb > 0) '$gb GB VRAM',
      if (readinessTier.trim().isNotEmpty) readinessTier.trim(),
    ];
    return parts.isEmpty ? 'Hardware check ready' : parts.join(' · ');
  }

  factory OnboardingHardwareSummary.fromDynamic(Object? raw) {
    if (raw is String && raw.trim().isNotEmpty) {
      return OnboardingHardwareSummary(summary: raw.trim());
    }
    if (raw is! Map) return const OnboardingHardwareSummary();
    final m = Map<String, dynamic>.from(raw);
    return OnboardingHardwareSummary(
      ramBytes: _asInt(m['ramBytes'] ?? m['RamBytes']),
      vramBytes: _asInt(m['vramBytes'] ?? m['VramBytes']),
      accelerators: _asStringList(m['accelerators'] ?? m['Accelerators']),
      readinessTier: _asText(m['readinessTier'] ?? m['ReadinessTier']),
      recommendedModelId: _asText(
        m['recommendedModelId'] ?? m['RecommendedModelId'],
      ),
      recommendedFit: _asText(m['recommendedFit'] ?? m['RecommendedFit']),
      summary: _asText(
        m['summary'] ?? m['Summary'],
        fallback: 'Hardware check ready',
      ),
    );
  }

  static int _asInt(Object? raw) =>
      raw is int ? raw : (raw is num ? raw.toInt() : 0);

  static String _asText(Object? raw, {String fallback = ''}) {
    final text = raw?.toString().trim() ?? '';
    return text.isEmpty ? fallback : text;
  }

  static List<String> _asStringList(Object? raw) =>
      raw is List ? [for (final item in raw) '$item'] : const [];
}

class OnboardingProbeData {
  const OnboardingProbeData({
    this.subscriptions = const [],
    this.hasLocalOllama = false,
    this.configuredCloudKeys = const [],
    this.hardware = const OnboardingHardwareSummary(),
    this.isOfflineFallback = false,
  });

  final List<OnboardingSubscriptionItem> subscriptions;
  final bool hasLocalOllama;
  final List<String> configuredCloudKeys;
  final OnboardingHardwareSummary hardware;
  final bool isOfflineFallback;

  List<OnboardingSubscriptionItem> get detectedSubscriptions =>
      subscriptions.where((s) => s.detected).toList(growable: false);

  factory OnboardingProbeData.offlineFallback() => const OnboardingProbeData(
    isOfflineFallback: true,
    hardware: OnboardingHardwareSummary(
      summary: 'Offline · hardware check skipped',
    ),
  );

  factory OnboardingProbeData.fromJson(Map<String, dynamic> json) {
    final rawSubs = json['subscriptions'] ?? json['Subscriptions'];
    final rawKeys = json['configuredCloudKeys'] ?? json['ConfiguredCloudKeys'];
    return OnboardingProbeData(
      subscriptions: rawSubs is List
          ? [
              for (final item in rawSubs.whereType<Map<Object?, Object?>>())
                OnboardingSubscriptionItem.fromJson(
                  Map<String, dynamic>.from(item),
                ),
            ]
          : const [],
      hasLocalOllama:
          json['hasLocalOllama'] == true || json['HasLocalOllama'] == true,
      configuredCloudKeys: rawKeys is List
          ? [for (final k in rawKeys) '$k']
          : const [],
      hardware: OnboardingHardwareSummary.fromDynamic(
        json['hardware'] ?? json['Hardware'],
      ),
    );
  }
}

class OnboardingResult {
  const OnboardingResult({
    required this.brainChoice,
    required this.voiceChecked,
    required this.pairingSkipped,
    this.selectedProviderId,
  });

  final OnboardingBrainChoice brainChoice;
  final bool voiceChecked;
  final bool pairingSkipped;
  final String? selectedProviderId;
}

class _OnboardingCard extends StatelessWidget {
  const _OnboardingCard({
    required this.eyebrow,
    required this.title,
    required this.subtitle,
    required this.child,
  });

  final String eyebrow;
  final String title;
  final String subtitle;
  final Widget child;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.all(28),
      decoration: BoxDecoration(
        color: _WarmPaperOnboardingFlowState._cardSurface,
        borderRadius: BorderRadius.circular(20),
        border: Border.all(color: _WarmPaperOnboardingFlowState._hairline),
        boxShadow: [
          BoxShadow(
            color: Colors.black.withValues(alpha: 0.04),
            blurRadius: 20,
            offset: const Offset(0, 8),
          ),
        ],
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          _buildEyebrow(),
          const SizedBox(height: 8),
          _buildTitle(),
          const SizedBox(height: 8),
          _buildSubtitle(),
          const SizedBox(height: 22),
          child,
        ],
      ),
    );
  }

  Widget _buildEyebrow() => Text(
    eyebrow,
    style: const TextStyle(
      fontSize: 11,
      fontWeight: FontWeight.w700,
      letterSpacing: 0.8,
      color: _WarmPaperOnboardingFlowState._inkMuted,
    ),
  );

  Widget _buildTitle() => Text(
    title,
    style: const TextStyle(
      fontSize: 20,
      fontWeight: FontWeight.w600,
      letterSpacing: -0.4,
      color: _WarmPaperOnboardingFlowState._inkStrong,
    ),
  );

  Widget _buildSubtitle() => Text(
    subtitle,
    style: const TextStyle(
      fontSize: 14,
      height: 1.45,
      color: _WarmPaperOnboardingFlowState._inkMuted,
    ),
  );
}

class _BrainChoiceTile extends StatelessWidget {
  const _BrainChoiceTile({
    super.key,
    required this.icon,
    required this.title,
    required this.badge,
    required this.description,
    required this.selected,
    required this.onTap,
  });

  final IconData icon;
  final String title;
  final String badge;
  final String description;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    return InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(14),
      child: AnimatedContainer(
        duration: const Duration(milliseconds: 160),
        padding: const EdgeInsets.all(16),
        decoration: _boxDecoration(),
        child: Row(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Icon(
              icon,
              size: 20,
              color: selected
                  ? _WarmPaperOnboardingFlowState._actionBlue
                  : _WarmPaperOnboardingFlowState._inkMuted,
            ),
            const SizedBox(width: 14),
            Expanded(child: _buildCopyColumn()),
          ],
        ),
      ),
    );
  }

  BoxDecoration _boxDecoration() => BoxDecoration(
    color: selected
        ? _WarmPaperOnboardingFlowState._actionBlue.withValues(alpha: 0.05)
        : _WarmPaperOnboardingFlowState._warmPaper,
    borderRadius: BorderRadius.circular(14),
    border: Border.all(
      color: selected
          ? _WarmPaperOnboardingFlowState._actionBlue
          : _WarmPaperOnboardingFlowState._hairline,
      width: selected ? 1.5 : 1,
    ),
  );

  Widget _buildCopyColumn() => Column(
    crossAxisAlignment: CrossAxisAlignment.start,
    children: [
      _buildTitleRow(),
      const SizedBox(height: 4),
      Text(
        description,
        style: const TextStyle(
          fontSize: 12.5,
          height: 1.4,
          color: _WarmPaperOnboardingFlowState._inkMuted,
        ),
      ),
    ],
  );

  Widget _buildTitleRow() => Row(
    children: [
      Flexible(
        child: Text(
          title,
          overflow: TextOverflow.ellipsis,
          style: const TextStyle(
            fontSize: 15,
            fontWeight: FontWeight.w600,
            color: _WarmPaperOnboardingFlowState._inkStrong,
          ),
        ),
      ),
      const SizedBox(width: 8),
      Container(
        padding: const EdgeInsets.symmetric(horizontal: 7, vertical: 2),
        decoration: BoxDecoration(
          color: _WarmPaperOnboardingFlowState._hairline,
          borderRadius: BorderRadius.circular(999),
        ),
        child: Text(
          badge,
          style: const TextStyle(
            fontSize: 11,
            fontWeight: FontWeight.w600,
            color: _WarmPaperOnboardingFlowState._inkMuted,
          ),
        ),
      ),
    ],
  );
}
