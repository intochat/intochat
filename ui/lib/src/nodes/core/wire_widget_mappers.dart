import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart'
    show ButtonVariant, ControlSize;

import '../../design/cards/approval_card.dart';
import '../../design/cards/chart/chart_card.dart';
import '../../design/cards/draft_card.dart';
import '../../design/cards/job_card.dart';
import '../../design/cards/secret_card.dart';
import '../../primitives/actions/button.dart';
import '../../primitives/primitives.dart' show TagTone;
import '../../primitives/primitives.dart' show IcInlineSaveState;
import '../../wire/wire.dart';

ApprovalState parseApprovalState(String status) =>
    switch (parseWireApprovalState(status)) {
      WireApprovalState.approved => ApprovalState.approved,
      WireApprovalState.rejected => ApprovalState.rejected,
      WireApprovalState.error => ApprovalState.error,
      WireApprovalState.pending => ApprovalState.pending,
    };

UiMixButtonStyle parseButtonVariant(ButtonVariant variant) => switch (variant) {
  ButtonVariant.primary => UiMixButtonStyle.primary,
  ButtonVariant.secondary => UiMixButtonStyle.secondary,
  ButtonVariant.soft => UiMixButtonStyle.soft,
  ButtonVariant.ghost => UiMixButtonStyle.ghost,
  ButtonVariant.dangerPrimary => UiMixButtonStyle.dangerPrimary,
  ButtonVariant.dangerSecondary => UiMixButtonStyle.danger,
  ButtonVariant.link => UiMixButtonStyle.link,
};

IcControlSize mapControlSize(ControlSize size) => switch (size) {
  ControlSize.sm => IcControlSize.sm,
  ControlSize.md => IcControlSize.md,
  ControlSize.lg => IcControlSize.lg,
};

IcInlineSaveState parseInlineSaveState(String raw) =>
    switch (parseWireInlineSaveState(raw)) {
      WireInlineSaveState.dirty => IcInlineSaveState.dirty,
      WireInlineSaveState.saving => IcInlineSaveState.saving,
      WireInlineSaveState.saved => IcInlineSaveState.saved,
      WireInlineSaveState.invalid => IcInlineSaveState.invalid,
      WireInlineSaveState.idle => IcInlineSaveState.idle,
    };

UiMixButtonStyle parseButtonStyle(String style, String tone) =>
    switch (parseWireButtonStyleKind(style, tone)) {
      WireButtonStyleKind.primary => UiMixButtonStyle.primary,
      WireButtonStyleKind.soft => UiMixButtonStyle.soft,
      WireButtonStyleKind.ghost => UiMixButtonStyle.ghost,
      WireButtonStyleKind.danger => UiMixButtonStyle.danger,
      WireButtonStyleKind.dangerPrimary => UiMixButtonStyle.dangerPrimary,
      WireButtonStyleKind.link => UiMixButtonStyle.link,
      WireButtonStyleKind.secondary => UiMixButtonStyle.secondary,
    };

IcControlSize? parseControlSize(String? raw) =>
    switch (parseWireControlSizeKind(raw)) {
      WireControlSizeKind.sm => IcControlSize.sm,
      WireControlSizeKind.md => IcControlSize.md,
      WireControlSizeKind.lg => IcControlSize.lg,
      null => null,
    };

ChartKind parseChartKind(String kind) => switch (parseWireChartKind(kind)) {
  WireChartKind.line => ChartKind.line,
  WireChartKind.area => ChartKind.area,
  WireChartKind.pie => ChartKind.pie,
  WireChartKind.columns => ChartKind.columns,
};

(String, TagTone) parseDiffChangeBadge(String changeKind) =>
    switch (parseWireDiffChangeVariant(changeKind)) {
      DiffChangeVariant.added => ('A', TagTone.done),
      DiffChangeVariant.deleted => ('D', TagTone.error),
      DiffChangeVariant.renamed => ('R', TagTone.accent),
      DiffChangeVariant.modified => ('M', TagTone.working),
    };

DraftChannel parseDraftChannel(String channel) =>
    switch (parseWireDraftChannel(channel)) {
      WireDraftChannel.slack => DraftChannel.slack,
      WireDraftChannel.sms => DraftChannel.sms,
      WireDraftChannel.email => DraftChannel.email,
    };

DraftState parseDraftState(String status) =>
    switch (parseWireDraftState(status)) {
      WireDraftState.sending => DraftState.sending,
      WireDraftState.sent => DraftState.sent,
      WireDraftState.scheduled => DraftState.scheduled,
      WireDraftState.discarded => DraftState.discarded,
      WireDraftState.error => DraftState.error,
      WireDraftState.pending => DraftState.pending,
    };

StepStatus parseJobStepStatus(String status) =>
    switch (parseWireJobStepStatus(status)) {
      WireJobStepStatus.running => StepStatus.running,
      WireJobStepStatus.done => StepStatus.done,
      WireJobStepStatus.failed => StepStatus.failed,
      WireJobStepStatus.waiting => StepStatus.waiting,
    };

JobState parseJobState(String status) => switch (parseWireJobState(status)) {
  WireJobState.done => JobState.done,
  WireJobState.cancelled => JobState.cancelled,
  WireJobState.error => JobState.error,
  WireJobState.running => JobState.running,
};

SecretState parseSecretState(String status) =>
    switch (parseWireSecretState(status)) {
      WireSecretState.entering => SecretState.entering,
      WireSecretState.saved => SecretState.saved,
      WireSecretState.skipped => SecretState.skipped,
      WireSecretState.pending => SecretState.pending,
    };
