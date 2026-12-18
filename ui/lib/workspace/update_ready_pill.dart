import 'package:flutter/material.dart';

/// Calm, unobtrusive `"Update ready · Restart"` pill for the Chat header or
/// Settings -> Updates bar.
///
/// Triggers a graceful Kernel shutdown + Velopack updater handoff via
/// [onRestartToUpdate] when tapped, without modal interruptions.
class UpdateReadyPill extends StatefulWidget {
  const UpdateReadyPill({
    super.key,
    required this.onRestartToUpdate,
    this.stagedVersion,
    this.visible = true,
  });

  /// Callback that flushes the Kernel journal and hands off to the updater.
  final Future<void> Function() onRestartToUpdate;

  /// Optional staged version label (e.g. `1.4.2`) shown in the tooltip.
  final String? stagedVersion;

  /// Controls visibility without unmounting the parent layout slot.
  final bool visible;

  @override
  State<UpdateReadyPill> createState() => _UpdateReadyPillState();
}

class _UpdateReadyPillState extends State<UpdateReadyPill> {
  bool _restarting = false;

  Future<void> _handlePressed() async {
    if (_restarting) {
      return;
    }
    setState(() => _restarting = true);
    try {
      await widget.onRestartToUpdate();
    } catch (_) {
      if (mounted) {
        setState(() => _restarting = false);
      }
      rethrow;
    }
  }

  @override
  Widget build(BuildContext context) {
    if (!widget.visible) {
      return const SizedBox.shrink();
    }

    final theme = Theme.of(context);
    final colors = theme.colorScheme;
    final compact = MediaQuery.sizeOf(context).width < 600;
    final reducedMotion = MediaQuery.disableAnimationsOf(context);
    final versionSuffix =
        widget.stagedVersion != null && widget.stagedVersion!.trim().isNotEmpty
        ? ' (v${widget.stagedVersion!.trim()})'
        : '';

    final label = _restarting ? 'Restarting…' : 'Update ready · Restart';
    final bgColor = colors.primaryContainer.withValues(alpha: 0.72);
    final fgColor = colors.onPrimaryContainer;
    final borderColor = colors.primary.withValues(alpha: 0.24);

    return Tooltip(
      message: 'Install staged update$versionSuffix and restart IntoChat',
      child: Semantics(
        button: true,
        enabled: !_restarting,
        label: label,
        child: AnimatedOpacity(
          opacity: _restarting ? 0.7 : 1.0,
          duration: reducedMotion
              ? Duration.zero
              : const Duration(milliseconds: 160),
          child: Material(
            color: bgColor,
            shape: StadiumBorder(side: BorderSide(color: borderColor)),
            clipBehavior: Clip.antiAlias,
            child: InkWell(
              onTap: _restarting ? null : _handlePressed,
              child: ConstrainedBox(
                constraints: BoxConstraints(minHeight: compact ? 44 : 32),
                child: Padding(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 12,
                    vertical: 6,
                  ),
                  child: Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      if (_restarting)
                        SizedBox(
                          width: 12,
                          height: 12,
                          child: CircularProgressIndicator(
                            strokeWidth: 1.8,
                            color: fgColor,
                          ),
                        )
                      else
                        Container(
                          width: 7,
                          height: 7,
                          decoration: BoxDecoration(
                            color: colors.primary,
                            shape: BoxShape.circle,
                          ),
                        ),
                      const SizedBox(width: 8),
                      Text(
                        label,
                        style: theme.textTheme.labelMedium?.copyWith(
                          color: fgColor,
                          fontWeight: FontWeight.w600,
                          letterSpacing: 0.1,
                        ),
                      ),
                    ],
                  ),
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}
