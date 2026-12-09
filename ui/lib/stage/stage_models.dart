import 'package:flutter/foundation.dart';

/// The durable unit of a collaborative session: a space's stage.
///
/// A stage owns surface references, participants and history. It never owns a
/// copy of a canvas, a thread or a file; a surface is a view over the domain
/// object that does.
@immutable
final class Stage {
  const Stage({
    required this.id,
    required this.title,
    required this.subtitle,
    required this.participants,
  });

  final String id;
  final String title;
  final String subtitle;
  final List<StageActor> participants;
}

enum StageActorKind { person, agent, automation }

@immutable
final class StageActor {
  const StageActor({
    required this.id,
    required this.name,
    required this.kind,
    this.initials,
  });

  final String id;
  final String name;
  final StageActorKind kind;
  final String? initials;

  bool get isAgent => kind == StageActorKind.agent;
}

enum StageMessageKind { person, ino, system }

@immutable
final class StageMessage {
  const StageMessage({
    required this.id,
    required this.author,
    required this.kind,
    required this.text,
  });

  final String id;
  final StageActor author;
  final StageMessageKind kind;
  final String text;
}

enum CanvasTone { neutral, accent, done, working }

/// A box on the stage canvas. Coordinates are normalised so one scene renders
/// at every width without a second layout model.
@immutable
final class CanvasNode {
  const CanvasNode({
    required this.id,
    required this.label,
    required this.detail,
    required this.x,
    required this.y,
    this.tone = CanvasTone.neutral,
    this.ghost = false,
  });

  final String id;
  final String label;
  final String detail;
  final double x;
  final double y;
  final CanvasTone tone;
  final bool ghost;

  CanvasNode copyWith({double? x, double? y, bool? ghost}) => CanvasNode(
    id: id,
    label: label,
    detail: detail,
    x: x ?? this.x,
    y: y ?? this.y,
    tone: tone,
    ghost: ghost ?? this.ghost,
  );
}

@immutable
final class CanvasEdge {
  const CanvasEdge({
    required this.from,
    required this.to,
    this.label,
    this.ghost = false,
  });

  final String from;
  final String to;
  final String? label;
  final bool ghost;
}
