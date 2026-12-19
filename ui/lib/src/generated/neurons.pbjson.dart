// This is a generated file - do not edit.
//
// Generated from neurons.proto.

// @dart = 3.3

// ignore_for_file: annotate_overrides, camel_case_types, comment_references
// ignore_for_file: constant_identifier_names
// ignore_for_file: curly_braces_in_flow_control_structures
// ignore_for_file: deprecated_member_use_from_same_package, library_prefixes
// ignore_for_file: non_constant_identifier_names, prefer_relative_imports
// ignore_for_file: unused_import

import 'dart:convert' as $convert;
import 'dart:core' as $core;
import 'dart:typed_data' as $typed_data;

@$core.Deprecated('Use followRequestDescriptor instead')
const FollowRequest$json = {
  '1': 'FollowRequest',
  '2': [
    {'1': 'brain_id', '3': 1, '4': 1, '5': 9, '10': 'brainId'},
    {'1': 'script', '3': 2, '4': 1, '5': 9, '10': 'script'},
    {'1': 'signal_aliases', '3': 3, '4': 3, '5': 9, '10': 'signalAliases'},
    {'1': 'publisher', '3': 4, '4': 1, '5': 9, '10': 'publisher'},
  ],
};

/// Descriptor for `FollowRequest`. Decode as a `google.protobuf.DescriptorProto`.
final $typed_data.Uint8List followRequestDescriptor = $convert.base64Decode(
    'Cg1Gb2xsb3dSZXF1ZXN0EhkKCGJyYWluX2lkGAEgASgJUgdicmFpbklkEhYKBnNjcmlwdBgCIA'
    'EoCVIGc2NyaXB0EiUKDnNpZ25hbF9hbGlhc2VzGAMgAygJUg1zaWduYWxBbGlhc2VzEhwKCXB1'
    'Ymxpc2hlchgEIAEoCVIJcHVibGlzaGVy');

@$core.Deprecated('Use callRequestDescriptor instead')
const CallRequest$json = {
  '1': 'CallRequest',
  '2': [
    {'1': 'brain_id', '3': 1, '4': 1, '5': 9, '10': 'brainId'},
    {'1': 'contract', '3': 2, '4': 1, '5': 9, '10': 'contract'},
    {'1': 'key', '3': 3, '4': 1, '5': 9, '10': 'key'},
    {'1': 'method', '3': 4, '4': 1, '5': 9, '10': 'method'},
    {'1': 'arguments', '3': 5, '4': 1, '5': 12, '10': 'arguments'},
  ],
};

/// Descriptor for `CallRequest`. Decode as a `google.protobuf.DescriptorProto`.
final $typed_data.Uint8List callRequestDescriptor = $convert.base64Decode(
    'CgtDYWxsUmVxdWVzdBIZCghicmFpbl9pZBgBIAEoCVIHYnJhaW5JZBIaCghjb250cmFjdBgCIA'
    'EoCVIIY29udHJhY3QSEAoDa2V5GAMgASgJUgNrZXkSFgoGbWV0aG9kGAQgASgJUgZtZXRob2QS'
    'HAoJYXJndW1lbnRzGAUgASgMUglhcmd1bWVudHM=');

@$core.Deprecated('Use callReplyDescriptor instead')
const CallReply$json = {
  '1': 'CallReply',
  '2': [
    {'1': 'result', '3': 1, '4': 1, '5': 12, '10': 'result'},
  ],
};

/// Descriptor for `CallReply`. Decode as a `google.protobuf.DescriptorProto`.
final $typed_data.Uint8List callReplyDescriptor =
    $convert.base64Decode('CglDYWxsUmVwbHkSFgoGcmVzdWx0GAEgASgMUgZyZXN1bHQ=');

@$core.Deprecated('Use watchSourceDescriptor instead')
const WatchSource$json = {
  '1': 'WatchSource',
  '2': [
    {'1': 'contract', '3': 1, '4': 1, '5': 9, '10': 'contract'},
    {'1': 'key', '3': 2, '4': 1, '5': 9, '10': 'key'},
    {'1': 'signal_types', '3': 3, '4': 3, '5': 9, '10': 'signalTypes'},
  ],
};

/// Descriptor for `WatchSource`. Decode as a `google.protobuf.DescriptorProto`.
final $typed_data.Uint8List watchSourceDescriptor = $convert.base64Decode(
    'CgtXYXRjaFNvdXJjZRIaCghjb250cmFjdBgBIAEoCVIIY29udHJhY3QSEAoDa2V5GAIgASgJUg'
    'NrZXkSIQoMc2lnbmFsX3R5cGVzGAMgAygJUgtzaWduYWxUeXBlcw==');

@$core.Deprecated('Use watchRequestDescriptor instead')
const WatchRequest$json = {
  '1': 'WatchRequest',
  '2': [
    {'1': 'brain_id', '3': 1, '4': 1, '5': 9, '10': 'brainId'},
    {
      '1': 'sources',
      '3': 2,
      '4': 3,
      '5': 11,
      '6': '.intochat.os.WatchSource',
      '10': 'sources'
    },
  ],
};

/// Descriptor for `WatchRequest`. Decode as a `google.protobuf.DescriptorProto`.
final $typed_data.Uint8List watchRequestDescriptor = $convert.base64Decode(
    'CgxXYXRjaFJlcXVlc3QSGQoIYnJhaW5faWQYASABKAlSB2JyYWluSWQSMgoHc291cmNlcxgCIA'
    'MoCzIYLmludG9jaGF0Lm9zLldhdGNoU291cmNlUgdzb3VyY2Vz');

@$core.Deprecated('Use signalEnvelopeDescriptor instead')
const SignalEnvelope$json = {
  '1': 'SignalEnvelope',
  '2': [
    {'1': 'source', '3': 1, '4': 1, '5': 9, '10': 'source'},
    {'1': 'type', '3': 2, '4': 1, '5': 9, '10': 'type'},
    {'1': 'publisher', '3': 3, '4': 1, '5': 9, '10': 'publisher'},
    {'1': 'sequence', '3': 4, '4': 1, '5': 3, '10': 'sequence'},
    {'1': 'payload', '3': 5, '4': 1, '5': 12, '10': 'payload'},
    {'1': 'server_time_ms', '3': 6, '4': 1, '5': 3, '10': 'serverTimeMs'},
  ],
};

/// Descriptor for `SignalEnvelope`. Decode as a `google.protobuf.DescriptorProto`.
final $typed_data.Uint8List signalEnvelopeDescriptor = $convert.base64Decode(
    'Cg5TaWduYWxFbnZlbG9wZRIWCgZzb3VyY2UYASABKAlSBnNvdXJjZRISCgR0eXBlGAIgASgJUg'
    'R0eXBlEhwKCXB1Ymxpc2hlchgDIAEoCVIJcHVibGlzaGVyEhoKCHNlcXVlbmNlGAQgASgDUghz'
    'ZXF1ZW5jZRIYCgdwYXlsb2FkGAUgASgMUgdwYXlsb2FkEiQKDnNlcnZlcl90aW1lX21zGAYgAS'
    'gDUgxzZXJ2ZXJUaW1lTXM=');

@$core.Deprecated('Use neuronStateRequestDescriptor instead')
const NeuronStateRequest$json = {
  '1': 'NeuronStateRequest',
  '2': [
    {'1': 'brain_id', '3': 1, '4': 1, '5': 9, '10': 'brainId'},
    {'1': 'contract', '3': 2, '4': 1, '5': 9, '10': 'contract'},
    {'1': 'key', '3': 3, '4': 1, '5': 9, '10': 'key'},
  ],
};

/// Descriptor for `NeuronStateRequest`. Decode as a `google.protobuf.DescriptorProto`.
final $typed_data.Uint8List neuronStateRequestDescriptor = $convert.base64Decode(
    'ChJOZXVyb25TdGF0ZVJlcXVlc3QSGQoIYnJhaW5faWQYASABKAlSB2JyYWluSWQSGgoIY29udH'
    'JhY3QYAiABKAlSCGNvbnRyYWN0EhAKA2tleRgDIAEoCVIDa2V5');

@$core.Deprecated('Use neuronStateReplyDescriptor instead')
const NeuronStateReply$json = {
  '1': 'NeuronStateReply',
  '2': [
    {'1': 'state_json', '3': 1, '4': 1, '5': 12, '10': 'stateJson'},
  ],
};

/// Descriptor for `NeuronStateReply`. Decode as a `google.protobuf.DescriptorProto`.
final $typed_data.Uint8List neuronStateReplyDescriptor = $convert.base64Decode(
    'ChBOZXVyb25TdGF0ZVJlcGx5Eh0KCnN0YXRlX2pzb24YASABKAxSCXN0YXRlSnNvbg==');

@$core.Deprecated('Use streamBrainActivityRequestDescriptor instead')
const StreamBrainActivityRequest$json = {
  '1': 'StreamBrainActivityRequest',
  '2': [
    {'1': 'brain_id', '3': 1, '4': 1, '5': 9, '10': 'brainId'},
    {
      '1': 'include_tier2_constellations',
      '3': 2,
      '4': 1,
      '5': 8,
      '10': 'includeTier2Constellations'
    },
    {'1': 'replay_seconds', '3': 3, '4': 1, '5': 5, '10': 'replaySeconds'},
  ],
};

/// Descriptor for `StreamBrainActivityRequest`. Decode as a `google.protobuf.DescriptorProto`.
final $typed_data.Uint8List streamBrainActivityRequestDescriptor =
    $convert.base64Decode(
        'ChpTdHJlYW1CcmFpbkFjdGl2aXR5UmVxdWVzdBIZCghicmFpbl9pZBgBIAEoCVIHYnJhaW5JZB'
        'JAChxpbmNsdWRlX3RpZXIyX2NvbnN0ZWxsYXRpb25zGAIgASgIUhppbmNsdWRlVGllcjJDb25z'
        'dGVsbGF0aW9ucxIlCg5yZXBsYXlfc2Vjb25kcxgDIAEoBVINcmVwbGF5U2Vjb25kcw==');

@$core.Deprecated('Use brainNodeProtoDescriptor instead')
const BrainNodeProto$json = {
  '1': 'BrainNodeProto',
  '2': [
    {'1': 'id', '3': 1, '4': 1, '5': 9, '10': 'id'},
    {'1': 'label', '3': 2, '4': 1, '5': 9, '10': 'label'},
    {'1': 'kind', '3': 3, '4': 1, '5': 9, '10': 'kind'},
    {'1': 'tier', '3': 4, '4': 1, '5': 5, '10': 'tier'},
    {'1': 'lobe_id', '3': 5, '4': 1, '5': 9, '10': 'lobeId'},
    {'1': 'contract_or_type', '3': 6, '4': 1, '5': 9, '10': 'contractOrType'},
    {'1': 'weight', '3': 7, '4': 1, '5': 1, '10': 'weight'},
    {'1': 'active', '3': 8, '4': 1, '5': 8, '10': 'active'},
    {'1': 'knot_modality', '3': 9, '4': 1, '5': 9, '10': 'knotModality'},
    {
      '1': 'is_stable_pattern',
      '3': 10,
      '4': 1,
      '5': 8,
      '10': 'isStablePattern'
    },
  ],
};

/// Descriptor for `BrainNodeProto`. Decode as a `google.protobuf.DescriptorProto`.
final $typed_data.Uint8List brainNodeProtoDescriptor = $convert.base64Decode(
    'Cg5CcmFpbk5vZGVQcm90bxIOCgJpZBgBIAEoCVICaWQSFAoFbGFiZWwYAiABKAlSBWxhYmVsEh'
    'IKBGtpbmQYAyABKAlSBGtpbmQSEgoEdGllchgEIAEoBVIEdGllchIXCgdsb2JlX2lkGAUgASgJ'
    'UgZsb2JlSWQSKAoQY29udHJhY3Rfb3JfdHlwZRgGIAEoCVIOY29udHJhY3RPclR5cGUSFgoGd2'
    'VpZ2h0GAcgASgBUgZ3ZWlnaHQSFgoGYWN0aXZlGAggASgIUgZhY3RpdmUSIwoNa25vdF9tb2Rh'
    'bGl0eRgJIAEoCVIMa25vdE1vZGFsaXR5EioKEWlzX3N0YWJsZV9wYXR0ZXJuGAogASgIUg9pc1'
    'N0YWJsZVBhdHRlcm4=');

@$core.Deprecated('Use brainEdgeProtoDescriptor instead')
const BrainEdgeProto$json = {
  '1': 'BrainEdgeProto',
  '2': [
    {'1': 'id', '3': 1, '4': 1, '5': 9, '10': 'id'},
    {'1': 'source_id', '3': 2, '4': 1, '5': 9, '10': 'sourceId'},
    {'1': 'target_id', '3': 3, '4': 1, '5': 9, '10': 'targetId'},
    {'1': 'kind', '3': 4, '4': 1, '5': 9, '10': 'kind'},
    {'1': 'label', '3': 5, '4': 1, '5': 9, '10': 'label'},
    {'1': 'weight', '3': 6, '4': 1, '5': 1, '10': 'weight'},
  ],
};

/// Descriptor for `BrainEdgeProto`. Decode as a `google.protobuf.DescriptorProto`.
final $typed_data.Uint8List brainEdgeProtoDescriptor = $convert.base64Decode(
    'Cg5CcmFpbkVkZ2VQcm90bxIOCgJpZBgBIAEoCVICaWQSGwoJc291cmNlX2lkGAIgASgJUghzb3'
    'VyY2VJZBIbCgl0YXJnZXRfaWQYAyABKAlSCHRhcmdldElkEhIKBGtpbmQYBCABKAlSBGtpbmQS'
    'FAoFbGFiZWwYBSABKAlSBWxhYmVsEhYKBndlaWdodBgGIAEoAVIGd2VpZ2h0');

@$core.Deprecated('Use brainVizObservatorySummaryProtoDescriptor instead')
const BrainVizObservatorySummaryProto$json = {
  '1': 'BrainVizObservatorySummaryProto',
  '2': [
    {
      '1': 'system1_offload_percent',
      '3': 1,
      '4': 1,
      '5': 1,
      '10': 'system1OffloadPercent'
    },
    {
      '1': 'fractal_dimension',
      '3': 2,
      '4': 1,
      '5': 1,
      '10': 'fractalDimension'
    },
    {
      '1': 'promoted_rule_count',
      '3': 3,
      '4': 1,
      '5': 5,
      '10': 'promotedRuleCount'
    },
    {'1': 'knot_count', '3': 4, '4': 1, '5': 5, '10': 'knotCount'},
    {
      '1': 'mean_gate_latency_ms',
      '3': 5,
      '4': 1,
      '5': 1,
      '10': 'meanGateLatencyMs'
    },
    {'1': 'pin_vault_status', '3': 6, '4': 1, '5': 9, '10': 'pinVaultStatus'},
    {
      '1': 'active_compartments',
      '3': 7,
      '4': 1,
      '5': 5,
      '10': 'activeCompartments'
    },
    {
      '1': 'parked_compartments',
      '3': 8,
      '4': 1,
      '5': 5,
      '10': 'parkedCompartments'
    },
    {'1': 'pool_ram_used_mb', '3': 9, '4': 1, '5': 1, '10': 'poolRamUsedMb'},
    {'1': 'pool_ram_limit_mb', '3': 10, '4': 1, '5': 1, '10': 'poolRamLimitMb'},
    {'1': 'replica_status', '3': 11, '4': 1, '5': 9, '10': 'replicaStatus'},
    {'1': 'active_replica', '3': 12, '4': 1, '5': 9, '10': 'activeReplica'},
  ],
};

/// Descriptor for `BrainVizObservatorySummaryProto`. Decode as a `google.protobuf.DescriptorProto`.
final $typed_data.Uint8List brainVizObservatorySummaryProtoDescriptor = $convert.base64Decode(
    'Ch9CcmFpblZpek9ic2VydmF0b3J5U3VtbWFyeVByb3RvEjYKF3N5c3RlbTFfb2ZmbG9hZF9wZX'
    'JjZW50GAEgASgBUhVzeXN0ZW0xT2ZmbG9hZFBlcmNlbnQSKwoRZnJhY3RhbF9kaW1lbnNpb24Y'
    'AiABKAFSEGZyYWN0YWxEaW1lbnNpb24SLgoTcHJvbW90ZWRfcnVsZV9jb3VudBgDIAEoBVIRcH'
    'JvbW90ZWRSdWxlQ291bnQSHQoKa25vdF9jb3VudBgEIAEoBVIJa25vdENvdW50Ei8KFG1lYW5f'
    'Z2F0ZV9sYXRlbmN5X21zGAUgASgBUhFtZWFuR2F0ZUxhdGVuY3lNcxIoChBwaW5fdmF1bHRfc3'
    'RhdHVzGAYgASgJUg5waW5WYXVsdFN0YXR1cxIvChNhY3RpdmVfY29tcGFydG1lbnRzGAcgASgF'
    'UhJhY3RpdmVDb21wYXJ0bWVudHMSLwoTcGFya2VkX2NvbXBhcnRtZW50cxgIIAEoBVIScGFya2'
    'VkQ29tcGFydG1lbnRzEicKEHBvb2xfcmFtX3VzZWRfbWIYCSABKAFSDXBvb2xSYW1Vc2VkTWIS'
    'KQoRcG9vbF9yYW1fbGltaXRfbWIYCiABKAFSDnBvb2xSYW1MaW1pdE1iEiUKDnJlcGxpY2Ffc3'
    'RhdHVzGAsgASgJUg1yZXBsaWNhU3RhdHVzEiUKDmFjdGl2ZV9yZXBsaWNhGAwgASgJUg1hY3Rp'
    'dmVSZXBsaWNh');

@$core.Deprecated('Use brainGraphSnapshotProtoDescriptor instead')
const BrainGraphSnapshotProto$json = {
  '1': 'BrainGraphSnapshotProto',
  '2': [
    {
      '1': 'nodes',
      '3': 1,
      '4': 3,
      '5': 11,
      '6': '.intochat.os.BrainNodeProto',
      '10': 'nodes'
    },
    {
      '1': 'edges',
      '3': 2,
      '4': 3,
      '5': 11,
      '6': '.intochat.os.BrainEdgeProto',
      '10': 'edges'
    },
    {'1': 'server_time_ms', '3': 3, '4': 1, '5': 3, '10': 'serverTimeMs'},
    {
      '1': 'observatory',
      '3': 6,
      '4': 1,
      '5': 11,
      '6': '.intochat.os.BrainVizObservatorySummaryProto',
      '10': 'observatory'
    },
  ],
};

/// Descriptor for `BrainGraphSnapshotProto`. Decode as a `google.protobuf.DescriptorProto`.
final $typed_data.Uint8List brainGraphSnapshotProtoDescriptor = $convert.base64Decode(
    'ChdCcmFpbkdyYXBoU25hcHNob3RQcm90bxIxCgVub2RlcxgBIAMoCzIbLmludG9jaGF0Lm9zLk'
    'JyYWluTm9kZVByb3RvUgVub2RlcxIxCgVlZGdlcxgCIAMoCzIbLmludG9jaGF0Lm9zLkJyYWlu'
    'RWRnZVByb3RvUgVlZGdlcxIkCg5zZXJ2ZXJfdGltZV9tcxgDIAEoA1IMc2VydmVyVGltZU1zEk'
    '4KC29ic2VydmF0b3J5GAYgASgLMiwuaW50b2NoYXQub3MuQnJhaW5WaXpPYnNlcnZhdG9yeVN1'
    'bW1hcnlQcm90b1ILb2JzZXJ2YXRvcnk=');

@$core.Deprecated('Use brainTopologyDeltaProtoDescriptor instead')
const BrainTopologyDeltaProto$json = {
  '1': 'BrainTopologyDeltaProto',
  '2': [
    {
      '1': 'upserted_nodes',
      '3': 1,
      '4': 3,
      '5': 11,
      '6': '.intochat.os.BrainNodeProto',
      '10': 'upsertedNodes'
    },
    {'1': 'removed_node_ids', '3': 2, '4': 3, '5': 9, '10': 'removedNodeIds'},
    {
      '1': 'upserted_edges',
      '3': 3,
      '4': 3,
      '5': 11,
      '6': '.intochat.os.BrainEdgeProto',
      '10': 'upsertedEdges'
    },
    {'1': 'removed_edge_ids', '3': 4, '4': 3, '5': 9, '10': 'removedEdgeIds'},
    {'1': 'server_time_ms', '3': 5, '4': 1, '5': 3, '10': 'serverTimeMs'},
    {
      '1': 'observatory',
      '3': 6,
      '4': 1,
      '5': 11,
      '6': '.intochat.os.BrainVizObservatorySummaryProto',
      '10': 'observatory'
    },
  ],
};

/// Descriptor for `BrainTopologyDeltaProto`. Decode as a `google.protobuf.DescriptorProto`.
final $typed_data.Uint8List brainTopologyDeltaProtoDescriptor = $convert.base64Decode(
    'ChdCcmFpblRvcG9sb2d5RGVsdGFQcm90bxJCCg51cHNlcnRlZF9ub2RlcxgBIAMoCzIbLmludG'
    '9jaGF0Lm9zLkJyYWluTm9kZVByb3RvUg11cHNlcnRlZE5vZGVzEigKEHJlbW92ZWRfbm9kZV9p'
    'ZHMYAiADKAlSDnJlbW92ZWROb2RlSWRzEkIKDnVwc2VydGVkX2VkZ2VzGAMgAygLMhsuaW50b2'
    'NoYXQub3MuQnJhaW5FZGdlUHJvdG9SDXVwc2VydGVkRWRnZXMSKAoQcmVtb3ZlZF9lZGdlX2lk'
    'cxgEIAMoCVIOcmVtb3ZlZEVkZ2VJZHMSJAoOc2VydmVyX3RpbWVfbXMYBSABKANSDHNlcnZlcl'
    'RpbWVNcxJOCgtvYnNlcnZhdG9yeRgGIAEoCzIsLmludG9jaGF0Lm9zLkJyYWluVml6T2JzZXJ2'
    'YXRvcnlTdW1tYXJ5UHJvdG9SC29ic2VydmF0b3J5');

@$core.Deprecated('Use signalFlightProtoDescriptor instead')
const SignalFlightProto$json = {
  '1': 'SignalFlightProto',
  '2': [
    {'1': 'id', '3': 1, '4': 1, '5': 9, '10': 'id'},
    {'1': 'kind', '3': 2, '4': 1, '5': 9, '10': 'kind'},
    {'1': 'source_id', '3': 3, '4': 1, '5': 9, '10': 'sourceId'},
    {'1': 'target_id', '3': 4, '4': 1, '5': 9, '10': 'targetId'},
    {'1': 'label', '3': 5, '4': 1, '5': 9, '10': 'label'},
    {'1': 'trace_id', '3': 6, '4': 1, '5': 9, '10': 'traceId'},
    {'1': 'duration_us', '3': 7, '4': 1, '5': 3, '10': 'durationUs'},
    {'1': 'is_error', '3': 8, '4': 1, '5': 8, '10': 'isError'},
    {'1': 'timestamp_ms', '3': 9, '4': 1, '5': 3, '10': 'timestampMs'},
  ],
};

/// Descriptor for `SignalFlightProto`. Decode as a `google.protobuf.DescriptorProto`.
final $typed_data.Uint8List signalFlightProtoDescriptor = $convert.base64Decode(
    'ChFTaWduYWxGbGlnaHRQcm90bxIOCgJpZBgBIAEoCVICaWQSEgoEa2luZBgCIAEoCVIEa2luZB'
    'IbCglzb3VyY2VfaWQYAyABKAlSCHNvdXJjZUlkEhsKCXRhcmdldF9pZBgEIAEoCVIIdGFyZ2V0'
    'SWQSFAoFbGFiZWwYBSABKAlSBWxhYmVsEhkKCHRyYWNlX2lkGAYgASgJUgd0cmFjZUlkEh8KC2'
    'R1cmF0aW9uX3VzGAcgASgDUgpkdXJhdGlvblVzEhkKCGlzX2Vycm9yGAggASgIUgdpc0Vycm9y'
    'EiEKDHRpbWVzdGFtcF9tcxgJIAEoA1ILdGltZXN0YW1wTXM=');

@$core.Deprecated('Use signalFlightBatchProtoDescriptor instead')
const SignalFlightBatchProto$json = {
  '1': 'SignalFlightBatchProto',
  '2': [
    {
      '1': 'flights',
      '3': 1,
      '4': 3,
      '5': 11,
      '6': '.intochat.os.SignalFlightProto',
      '10': 'flights'
    },
    {'1': 'server_time_ms', '3': 2, '4': 1, '5': 3, '10': 'serverTimeMs'},
  ],
};

/// Descriptor for `SignalFlightBatchProto`. Decode as a `google.protobuf.DescriptorProto`.
final $typed_data.Uint8List signalFlightBatchProtoDescriptor = $convert.base64Decode(
    'ChZTaWduYWxGbGlnaHRCYXRjaFByb3RvEjgKB2ZsaWdodHMYASADKAsyHi5pbnRvY2hhdC5vcy'
    '5TaWduYWxGbGlnaHRQcm90b1IHZmxpZ2h0cxIkCg5zZXJ2ZXJfdGltZV9tcxgCIAEoA1IMc2Vy'
    'dmVyVGltZU1z');

@$core.Deprecated('Use brainActivityFrameProtoDescriptor instead')
const BrainActivityFrameProto$json = {
  '1': 'BrainActivityFrameProto',
  '2': [
    {
      '1': 'snapshot',
      '3': 1,
      '4': 1,
      '5': 11,
      '6': '.intochat.os.BrainGraphSnapshotProto',
      '9': 0,
      '10': 'snapshot'
    },
    {
      '1': 'delta',
      '3': 2,
      '4': 1,
      '5': 11,
      '6': '.intochat.os.BrainTopologyDeltaProto',
      '9': 0,
      '10': 'delta'
    },
    {
      '1': 'flights',
      '3': 3,
      '4': 1,
      '5': 11,
      '6': '.intochat.os.SignalFlightBatchProto',
      '9': 0,
      '10': 'flights'
    },
  ],
  '8': [
    {'1': 'payload'},
  ],
};

/// Descriptor for `BrainActivityFrameProto`. Decode as a `google.protobuf.DescriptorProto`.
final $typed_data.Uint8List brainActivityFrameProtoDescriptor = $convert.base64Decode(
    'ChdCcmFpbkFjdGl2aXR5RnJhbWVQcm90bxJCCghzbmFwc2hvdBgBIAEoCzIkLmludG9jaGF0Lm'
    '9zLkJyYWluR3JhcGhTbmFwc2hvdFByb3RvSABSCHNuYXBzaG90EjwKBWRlbHRhGAIgASgLMiQu'
    'aW50b2NoYXQub3MuQnJhaW5Ub3BvbG9neURlbHRhUHJvdG9IAFIFZGVsdGESPwoHZmxpZ2h0cx'
    'gDIAEoCzIjLmludG9jaGF0Lm9zLlNpZ25hbEZsaWdodEJhdGNoUHJvdG9IAFIHZmxpZ2h0c0IJ'
    'CgdwYXlsb2Fk');

@$core.Deprecated('Use inspectBrainElementRequestDescriptor instead')
const InspectBrainElementRequest$json = {
  '1': 'InspectBrainElementRequest',
  '2': [
    {'1': 'brain_id', '3': 1, '4': 1, '5': 9, '10': 'brainId'},
    {'1': 'element_id', '3': 2, '4': 1, '5': 9, '10': 'elementId'},
    {'1': 'element_kind', '3': 3, '4': 1, '5': 9, '10': 'elementKind'},
    {'1': 'trace_id', '3': 4, '4': 1, '5': 9, '10': 'traceId'},
  ],
};

/// Descriptor for `InspectBrainElementRequest`. Decode as a `google.protobuf.DescriptorProto`.
final $typed_data.Uint8List inspectBrainElementRequestDescriptor =
    $convert.base64Decode(
        'ChpJbnNwZWN0QnJhaW5FbGVtZW50UmVxdWVzdBIZCghicmFpbl9pZBgBIAEoCVIHYnJhaW5JZB'
        'IdCgplbGVtZW50X2lkGAIgASgJUgllbGVtZW50SWQSIQoMZWxlbWVudF9raW5kGAMgASgJUgtl'
        'bGVtZW50S2luZBIZCgh0cmFjZV9pZBgEIAEoCVIHdHJhY2VJZA==');

@$core.Deprecated('Use causalHopProtoDescriptor instead')
const CausalHopProto$json = {
  '1': 'CausalHopProto',
  '2': [
    {'1': 'source_id', '3': 1, '4': 1, '5': 9, '10': 'sourceId'},
    {'1': 'target_id', '3': 2, '4': 1, '5': 9, '10': 'targetId'},
    {'1': 'kind', '3': 3, '4': 1, '5': 9, '10': 'kind'},
    {'1': 'label', '3': 4, '4': 1, '5': 9, '10': 'label'},
    {'1': 'duration_us', '3': 5, '4': 1, '5': 3, '10': 'durationUs'},
    {'1': 'is_error', '3': 6, '4': 1, '5': 8, '10': 'isError'},
    {'1': 'timestamp_ms', '3': 7, '4': 1, '5': 3, '10': 'timestampMs'},
  ],
};

/// Descriptor for `CausalHopProto`. Decode as a `google.protobuf.DescriptorProto`.
final $typed_data.Uint8List causalHopProtoDescriptor = $convert.base64Decode(
    'Cg5DYXVzYWxIb3BQcm90bxIbCglzb3VyY2VfaWQYASABKAlSCHNvdXJjZUlkEhsKCXRhcmdldF'
    '9pZBgCIAEoCVIIdGFyZ2V0SWQSEgoEa2luZBgDIAEoCVIEa2luZBIUCgVsYWJlbBgEIAEoCVIF'
    'bGFiZWwSHwoLZHVyYXRpb25fdXMYBSABKANSCmR1cmF0aW9uVXMSGQoIaXNfZXJyb3IYBiABKA'
    'hSB2lzRXJyb3ISIQoMdGltZXN0YW1wX21zGAcgASgDUgt0aW1lc3RhbXBNcw==');

@$core.Deprecated('Use inspectBrainElementReplyDescriptor instead')
const InspectBrainElementReply$json = {
  '1': 'InspectBrainElementReply',
  '2': [
    {'1': 'element_id', '3': 1, '4': 1, '5': 9, '10': 'elementId'},
    {'1': 'title', '3': 2, '4': 1, '5': 9, '10': 'title'},
    {'1': 'kind', '3': 3, '4': 1, '5': 9, '10': 'kind'},
    {'1': 'state_json', '3': 4, '4': 1, '5': 9, '10': 'stateJson'},
    {'1': 'payload_json', '3': 5, '4': 1, '5': 9, '10': 'payloadJson'},
    {'1': 'csharp_source', '3': 6, '4': 1, '5': 9, '10': 'csharpSource'},
    {'1': 'feature_source', '3': 7, '4': 1, '5': 9, '10': 'featureSource'},
    {
      '1': 'causal_chain',
      '3': 8,
      '4': 3,
      '5': 11,
      '6': '.intochat.os.CausalHopProto',
      '10': 'causalChain'
    },
  ],
};

/// Descriptor for `InspectBrainElementReply`. Decode as a `google.protobuf.DescriptorProto`.
final $typed_data.Uint8List inspectBrainElementReplyDescriptor = $convert.base64Decode(
    'ChhJbnNwZWN0QnJhaW5FbGVtZW50UmVwbHkSHQoKZWxlbWVudF9pZBgBIAEoCVIJZWxlbWVudE'
    'lkEhQKBXRpdGxlGAIgASgJUgV0aXRsZRISCgRraW5kGAMgASgJUgRraW5kEh0KCnN0YXRlX2pz'
    'b24YBCABKAlSCXN0YXRlSnNvbhIhCgxwYXlsb2FkX2pzb24YBSABKAlSC3BheWxvYWRKc29uEi'
    'MKDWNzaGFycF9zb3VyY2UYBiABKAlSDGNzaGFycFNvdXJjZRIlCg5mZWF0dXJlX3NvdXJjZRgH'
    'IAEoCVINZmVhdHVyZVNvdXJjZRI+CgxjYXVzYWxfY2hhaW4YCCADKAsyGy5pbnRvY2hhdC5vcy'
    '5DYXVzYWxIb3BQcm90b1ILY2F1c2FsQ2hhaW4=');
