part of 'model_picker.dart';

class ModelPickerPopover extends StatefulWidget {
  const ModelPickerPopover({
    super.key,
    required this.models,
    this.activeModelId,
    this.onSelect,
    this.onPin,
    this.onSaveProviderKey,
    this.onOpenApiKeys,
    this.onDownloadLocalModel,
  });

  final List<ModelChoice> models;
  final String? activeModelId;
  final ValueChanged<String>? onSelect;
  final ValueChanged<String>? onPin;
  final ProviderKeySaver? onSaveProviderKey;
  final VoidCallback? onOpenApiKeys;
  final Future<void> Function(String modelId)? onDownloadLocalModel;

  @override
  State<ModelPickerPopover> createState() => _ModelPickerPopoverState();
}

class _ModelPickerPopoverState extends State<ModelPickerPopover> {
  bool _cloudExpanded = false;
  ModelChoice? _unlockingChoice;
  final TextEditingController _apiKeyCtrl = TextEditingController();
  bool _savingKey = false;
  String? _keyError;
  final Set<String> _downloadingIds = <String>{};
  final Set<String> _downloadedIds = <String>{};

  @override
  void initState() {
    super.initState();
    final hasLocal = widget.models.any(
      (m) => parseModelSection(m.section) == WireModelSection.local,
    );
    final activeId = widget.activeModelId;
    final activeIsCloudByok =
        activeId != null &&
        widget.models.any(
          (m) =>
              m.id == activeId &&
              parseModelSection(m.section) == WireModelSection.cloud &&
              !_isCloudSparkModel(m) &&
              !_isAntigravityModel(m),
        );
    _cloudExpanded = activeIsCloudByok || !hasLocal;
  }

  Future<void> _downloadLocal(String modelId) async {
    final downloader = widget.onDownloadLocalModel;
    if (downloader == null || _downloadingIds.contains(modelId)) return;
    setState(() => _downloadingIds.add(modelId));
    try {
      await downloader(modelId);
      if (mounted) {
        setState(() {
          _downloadingIds.remove(modelId);
          _downloadedIds.add(modelId);
        });
      }
    } catch (_) {
      if (mounted) {
        setState(() => _downloadingIds.remove(modelId));
      }
    }
  }

  @override
  void dispose() {
    _apiKeyCtrl.dispose();
    super.dispose();
  }

  Future<void> _submitInlineKey() async {
    final target = _unlockingChoice;
    final saver = widget.onSaveProviderKey;
    if (target == null || saver == null || _savingKey) return;
    final providerId = resolveKeyedProviderId(target);
    final key = _apiKeyCtrl.text.trim();
    if (providerId == null || key.isEmpty) {
      setState(() => _keyError = 'Paste a valid API key.');
      return;
    }
    setState(() {
      _savingKey = true;
      _keyError = null;
    });
    try {
      await saver(providerId, key);
      if (mounted && widget.onSelect != null) {
        widget.onSelect!(target.id);
      }
    } catch (_) {
      if (mounted) {
        setState(() {
          _savingKey = false;
          _keyError =
              'Could not save key. Save your brain first or check Vault.';
        });
      }
    }
  }

  String _resolveRecommendedModelId(List<ModelChoice> sparkModels) {
    for (final m in widget.models) {
      if (isAutoModelId(m.id) && m.available) return m.id;
    }
    for (final m in sparkModels) {
      if (m.available) return m.id;
    }
    return 'intochat/spark-free';
  }

  void _rebuild(VoidCallback fn) => setState(fn);

  @override
  Widget build(BuildContext context) => _buildPopover(context);
}
