import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart'
    show ButtonVariant, ControlSize;

import 'package:intochat_os_flutter_shell/src/nodes/cards/approval_card.dart';
import 'package:intochat_os_flutter_shell/src/nodes/cards/chart/chart_card.dart';
import '../../primitives/actions/button.dart';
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
