import 'package:flutter/material.dart';

import '../theme/icons/scene_palette.dart';
import '../theme/colors/ui_colors.dart';
import 'brain_viz_models.dart';

/// Theme-aware color palette for the 3D Whole-Brain Observatory.
///
/// Strictly derives every color from [UiColors] and `scene_palette.dart`
/// tokens so light/dark modes across all 7 OS UI Identities remain compliant.
@immutable
final class BrainVizPalette {
  const BrainVizPalette({
    required this.colors,
    required this.signalCyan,
    required this.invokeViolet,
    required this.memoryMint,
    required this.memoryMagenta,
    required this.confirmationAmber,
    required this.faultCrimson,
    required this.lobeCore,
    required this.twinNode,
    required this.scriptNode,
    required this.relateTeal,
    required this.edgeWire,
    required this.edgeDimmed,
    required this.labelFill,
    required this.labelBorder,
    required this.labelText,
    required this.haloHighlight,
  });

  factory BrainVizPalette.of(BuildContext context) =>
      BrainVizPalette.fromColors(UiColors.of(context));

  factory BrainVizPalette.fromColors(UiColors c) {
    final isDark = c.isDark;
    return BrainVizPalette(
      colors: c,
      signalCyan: isDark ? FlameScenePalette.info : c.accent,
      invokeViolet: isDark
          ? SpatialClusterColors.system
          : AppTilePalette.tasks.bottom,
      memoryMint: isDark ? FlameScenePalette.successBright : c.done,
      memoryMagenta: isDark
          ? AppTilePalette.figcraft.top
          : AppTilePalette.figcraft.bottom,
      confirmationAmber: isDark ? FlameScenePalette.warning : c.working,
      faultCrimson: isDark ? FlameScenePalette.errorSoft : c.error,
      lobeCore: c.accent,
      twinNode: isDark ? OrbPalette.waiting : AppTilePalette.ino.bottom,
      scriptNode: isDark ? SpatialClusterColors.data : c.working,
      relateTeal: isDark
          ? AppTilePalette.solidcraft.top
          : AppTilePalette.solidcraft.bottom,
      edgeWire: c.borderStrong.withValues(alpha: isDark ? 0.24 : 0.20),
      edgeDimmed: c.borderHairline.withValues(alpha: isDark ? 0.14 : 0.16),
      labelFill: c.surfaceElevated.withValues(alpha: isDark ? 0.86 : 0.92),
      labelBorder: c.borderHairline.withValues(alpha: 0.72),
      labelText: c.textStrong,
      haloHighlight: isDark ? BrainScenePalette.highlight : c.surfaceInk,
    );
  }

  final UiColors colors;

  /// `SignalPublished` / `SignalDelivered` — Electric Cyan.
  final Color signalCyan;

  /// `NeuronInvoke` (`Brain.Get<T>` call) — Royal Violet.
  final Color invokeViolet;

  /// `MemoryRead` — Mint.
  final Color memoryMint;

  /// `MemoryWrite` — Magenta.
  final Color memoryMagenta;

  /// `ConfirmationGate` — Warm Amber.
  final Color confirmationAmber;

  /// `Fault` (`isError == true`) — Crimson.
  final Color faultCrimson;

  final Color lobeCore;
  final Color twinNode;
  final Color scriptNode;
  final Color relateTeal;
  final Color edgeWire;
  final Color edgeDimmed;
  final Color labelFill;
  final Color labelBorder;
  final Color labelText;
  final Color haloHighlight;

  Color colorForActivity(BrainActivityKind kind, {bool isError = false}) {
    if (isError || kind == BrainActivityKind.fault) {
      return faultCrimson;
    }
    return switch (kind) {
      BrainActivityKind.signalPublished ||
      BrainActivityKind.signalDelivered => signalCyan,
      BrainActivityKind.neuronInvoke => invokeViolet,
      BrainActivityKind.memoryRead => memoryMint,
      BrainActivityKind.memoryWrite => memoryMagenta,
      BrainActivityKind.confirmationGate => confirmationAmber,
      BrainActivityKind.fault => faultCrimson,
    };
  }

  Color colorForEdgeKind(BrainVizEdgeKind kind) => switch (kind) {
    BrainVizEdgeKind.signal => signalCyan,
    BrainVizEdgeKind.invoke => invokeViolet,
    BrainVizEdgeKind.memoryRead => memoryMint,
    BrainVizEdgeKind.memoryWrite => memoryMagenta,
    BrainVizEdgeKind.relation => relateTeal,
    BrainVizEdgeKind.confirmation => confirmationAmber,
    BrainVizEdgeKind.inhibits => faultCrimson,
  };

  Color colorForNode(BrainVizNode node) {
    if (node.isError || node.status == 'error') {
      return faultCrimson;
    }
    if (node.status == 'needsYou' || node.status == 'warning') {
      return confirmationAmber;
    }
    if (node.knotModality.isNotEmpty) {
      if (colorForKnotModality(node.knotModality) case final modalityColor?) {
        return modalityColor;
      }
    }
    return switch (node.kind) {
      BrainVizNodeKind.lobe => lobeColor(node.id),
      BrainVizNodeKind.twin => twinNode,
      BrainVizNodeKind.screen => signalCyan,
      BrainVizNodeKind.script => scriptNode,
      BrainVizNodeKind.memoryRule => memoryMagenta,
      BrainVizNodeKind.memoryFact => memoryMint,
      BrainVizNodeKind.memoryEpisode => invokeViolet,
      BrainVizNodeKind.relateNode => relateTeal,
      BrainVizNodeKind.unknown => colors.textMuted,
    };
  }

  /// Resolves theme-token color coding for a Zettel-Knot's `KnotModality`.
  Color? colorForKnotModality(String modality) {
    final key = modality.trim().toLowerCase().replaceAll('_', '');
    return switch (key) {
      'image' || 'raster' || 'visual' => memoryMagenta,
      'audio' || 'speech' => signalCyan,
      'video' => invokeViolet,
      'code' || 'structuralref' || 'csharp' => relateTeal,
      'toolbinding' || 'tool' => scriptNode,
      'stablepattern' || 'abstraction' || 'pattern' => confirmationAmber,
      'text' || 'semantic' || 'fact' => memoryMint,
      _ => null,
    };
  }

  Color lobeColor(String lobeId) {
    if (lobeId.contains('memory')) return memoryMint;
    if (lobeId.contains('relate')) return relateTeal;
    if (lobeId.contains('task') || lobeId.contains('work')) return scriptNode;
    if (lobeId.contains('brain') || lobeId.contains('ino')) return lobeCore;
    if (lobeId.contains('media') || lobeId.contains('studio')) {
      return memoryMagenta;
    }
    final hash = lobeId.hashCode.abs() % 5;
    return switch (hash) {
      0 => lobeCore,
      1 => signalCyan,
      2 => invokeViolet,
      3 => memoryMint,
      _ => scriptNode,
    };
  }

  @override
  bool operator ==(Object other) =>
      identical(this, other) ||
      other is BrainVizPalette && other.colors == colors;

  @override
  int get hashCode => colors.hashCode;
}
