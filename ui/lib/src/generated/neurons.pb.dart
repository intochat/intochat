// This is a generated file - do not edit.
//
// Generated from neurons.proto.

// @dart = 3.3

// ignore_for_file: annotate_overrides, camel_case_types, comment_references
// ignore_for_file: constant_identifier_names
// ignore_for_file: curly_braces_in_flow_control_structures
// ignore_for_file: deprecated_member_use_from_same_package, library_prefixes
// ignore_for_file: non_constant_identifier_names, prefer_relative_imports

import 'dart:core' as $core;

import 'package:fixnum/fixnum.dart' as $fixnum;
import 'package:protobuf/protobuf.dart' as $pb;

export 'package:protobuf/protobuf.dart' show GeneratedMessageGenericExtensions;

class FollowRequest extends $pb.GeneratedMessage {
  factory FollowRequest({
    $core.String? brainId,
    $core.String? script,
    $core.Iterable<$core.String>? signalAliases,
    $core.String? publisher,
  }) {
    final result = create();
    if (brainId != null) result.brainId = brainId;
    if (script != null) result.script = script;
    if (signalAliases != null) result.signalAliases.addAll(signalAliases);
    if (publisher != null) result.publisher = publisher;
    return result;
  }

  FollowRequest._();

  factory FollowRequest.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory FollowRequest.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'FollowRequest',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOS(1, _omitFieldNames ? '' : 'brainId')
    ..aOS(2, _omitFieldNames ? '' : 'script')
    ..pPS(3, _omitFieldNames ? '' : 'signalAliases')
    ..aOS(4, _omitFieldNames ? '' : 'publisher')
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  FollowRequest clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  FollowRequest copyWith(void Function(FollowRequest) updates) =>
      super.copyWith((message) => updates(message as FollowRequest))
          as FollowRequest;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static FollowRequest create() => FollowRequest._();
  @$core.override
  FollowRequest createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static FollowRequest getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<FollowRequest>(create);
  static FollowRequest? _defaultInstance;

  @$pb.TagNumber(1)
  $core.String get brainId => $_getSZ(0);
  @$pb.TagNumber(1)
  set brainId($core.String value) => $_setString(0, value);
  @$pb.TagNumber(1)
  $core.bool hasBrainId() => $_has(0);
  @$pb.TagNumber(1)
  void clearBrainId() => $_clearField(1);

  @$pb.TagNumber(2)
  $core.String get script => $_getSZ(1);
  @$pb.TagNumber(2)
  set script($core.String value) => $_setString(1, value);
  @$pb.TagNumber(2)
  $core.bool hasScript() => $_has(1);
  @$pb.TagNumber(2)
  void clearScript() => $_clearField(2);

  @$pb.TagNumber(3)
  $pb.PbList<$core.String> get signalAliases => $_getList(2);

  @$pb.TagNumber(4)
  $core.String get publisher => $_getSZ(3);
  @$pb.TagNumber(4)
  set publisher($core.String value) => $_setString(3, value);
  @$pb.TagNumber(4)
  $core.bool hasPublisher() => $_has(3);
  @$pb.TagNumber(4)
  void clearPublisher() => $_clearField(4);
}

class CallRequest extends $pb.GeneratedMessage {
  factory CallRequest({
    $core.String? brainId,
    $core.String? contract,
    $core.String? key,
    $core.String? method,
    $core.List<$core.int>? arguments,
  }) {
    final result = create();
    if (brainId != null) result.brainId = brainId;
    if (contract != null) result.contract = contract;
    if (key != null) result.key = key;
    if (method != null) result.method = method;
    if (arguments != null) result.arguments = arguments;
    return result;
  }

  CallRequest._();

  factory CallRequest.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory CallRequest.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'CallRequest',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOS(1, _omitFieldNames ? '' : 'brainId')
    ..aOS(2, _omitFieldNames ? '' : 'contract')
    ..aOS(3, _omitFieldNames ? '' : 'key')
    ..aOS(4, _omitFieldNames ? '' : 'method')
    ..a<$core.List<$core.int>>(
        5, _omitFieldNames ? '' : 'arguments', $pb.PbFieldType.OY)
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  CallRequest clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  CallRequest copyWith(void Function(CallRequest) updates) =>
      super.copyWith((message) => updates(message as CallRequest))
          as CallRequest;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static CallRequest create() => CallRequest._();
  @$core.override
  CallRequest createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static CallRequest getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<CallRequest>(create);
  static CallRequest? _defaultInstance;

  @$pb.TagNumber(1)
  $core.String get brainId => $_getSZ(0);
  @$pb.TagNumber(1)
  set brainId($core.String value) => $_setString(0, value);
  @$pb.TagNumber(1)
  $core.bool hasBrainId() => $_has(0);
  @$pb.TagNumber(1)
  void clearBrainId() => $_clearField(1);

  @$pb.TagNumber(2)
  $core.String get contract => $_getSZ(1);
  @$pb.TagNumber(2)
  set contract($core.String value) => $_setString(1, value);
  @$pb.TagNumber(2)
  $core.bool hasContract() => $_has(1);
  @$pb.TagNumber(2)
  void clearContract() => $_clearField(2);

  @$pb.TagNumber(3)
  $core.String get key => $_getSZ(2);
  @$pb.TagNumber(3)
  set key($core.String value) => $_setString(2, value);
  @$pb.TagNumber(3)
  $core.bool hasKey() => $_has(2);
  @$pb.TagNumber(3)
  void clearKey() => $_clearField(3);

  @$pb.TagNumber(4)
  $core.String get method => $_getSZ(3);
  @$pb.TagNumber(4)
  set method($core.String value) => $_setString(3, value);
  @$pb.TagNumber(4)
  $core.bool hasMethod() => $_has(3);
  @$pb.TagNumber(4)
  void clearMethod() => $_clearField(4);

  @$pb.TagNumber(5)
  $core.List<$core.int> get arguments => $_getN(4);
  @$pb.TagNumber(5)
  set arguments($core.List<$core.int> value) => $_setBytes(4, value);
  @$pb.TagNumber(5)
  $core.bool hasArguments() => $_has(4);
  @$pb.TagNumber(5)
  void clearArguments() => $_clearField(5);
}

class CallReply extends $pb.GeneratedMessage {
  factory CallReply({
    $core.List<$core.int>? result,
  }) {
    final result$ = create();
    if (result != null) result$.result = result;
    return result$;
  }

  CallReply._();

  factory CallReply.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory CallReply.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'CallReply',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..a<$core.List<$core.int>>(
        1, _omitFieldNames ? '' : 'result', $pb.PbFieldType.OY)
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  CallReply clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  CallReply copyWith(void Function(CallReply) updates) =>
      super.copyWith((message) => updates(message as CallReply)) as CallReply;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static CallReply create() => CallReply._();
  @$core.override
  CallReply createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static CallReply getDefault() =>
      _defaultInstance ??= $pb.GeneratedMessage.$_defaultFor<CallReply>(create);
  static CallReply? _defaultInstance;

  @$pb.TagNumber(1)
  $core.List<$core.int> get result => $_getN(0);
  @$pb.TagNumber(1)
  set result($core.List<$core.int> value) => $_setBytes(0, value);
  @$pb.TagNumber(1)
  $core.bool hasResult() => $_has(0);
  @$pb.TagNumber(1)
  void clearResult() => $_clearField(1);
}

class WatchSource extends $pb.GeneratedMessage {
  factory WatchSource({
    $core.String? contract,
    $core.String? key,
    $core.Iterable<$core.String>? signalTypes,
  }) {
    final result = create();
    if (contract != null) result.contract = contract;
    if (key != null) result.key = key;
    if (signalTypes != null) result.signalTypes.addAll(signalTypes);
    return result;
  }

  WatchSource._();

  factory WatchSource.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory WatchSource.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'WatchSource',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOS(1, _omitFieldNames ? '' : 'contract')
    ..aOS(2, _omitFieldNames ? '' : 'key')
    ..pPS(3, _omitFieldNames ? '' : 'signalTypes')
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  WatchSource clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  WatchSource copyWith(void Function(WatchSource) updates) =>
      super.copyWith((message) => updates(message as WatchSource))
          as WatchSource;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static WatchSource create() => WatchSource._();
  @$core.override
  WatchSource createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static WatchSource getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<WatchSource>(create);
  static WatchSource? _defaultInstance;

  @$pb.TagNumber(1)
  $core.String get contract => $_getSZ(0);
  @$pb.TagNumber(1)
  set contract($core.String value) => $_setString(0, value);
  @$pb.TagNumber(1)
  $core.bool hasContract() => $_has(0);
  @$pb.TagNumber(1)
  void clearContract() => $_clearField(1);

  @$pb.TagNumber(2)
  $core.String get key => $_getSZ(1);
  @$pb.TagNumber(2)
  set key($core.String value) => $_setString(1, value);
  @$pb.TagNumber(2)
  $core.bool hasKey() => $_has(1);
  @$pb.TagNumber(2)
  void clearKey() => $_clearField(2);

  @$pb.TagNumber(3)
  $pb.PbList<$core.String> get signalTypes => $_getList(2);
}

class WatchRequest extends $pb.GeneratedMessage {
  factory WatchRequest({
    $core.String? brainId,
    $core.Iterable<WatchSource>? sources,
  }) {
    final result = create();
    if (brainId != null) result.brainId = brainId;
    if (sources != null) result.sources.addAll(sources);
    return result;
  }

  WatchRequest._();

  factory WatchRequest.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory WatchRequest.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'WatchRequest',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOS(1, _omitFieldNames ? '' : 'brainId')
    ..pPM<WatchSource>(2, _omitFieldNames ? '' : 'sources',
        subBuilder: WatchSource.create)
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  WatchRequest clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  WatchRequest copyWith(void Function(WatchRequest) updates) =>
      super.copyWith((message) => updates(message as WatchRequest))
          as WatchRequest;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static WatchRequest create() => WatchRequest._();
  @$core.override
  WatchRequest createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static WatchRequest getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<WatchRequest>(create);
  static WatchRequest? _defaultInstance;

  @$pb.TagNumber(1)
  $core.String get brainId => $_getSZ(0);
  @$pb.TagNumber(1)
  set brainId($core.String value) => $_setString(0, value);
  @$pb.TagNumber(1)
  $core.bool hasBrainId() => $_has(0);
  @$pb.TagNumber(1)
  void clearBrainId() => $_clearField(1);

  @$pb.TagNumber(2)
  $pb.PbList<WatchSource> get sources => $_getList(1);
}

class SignalEnvelope extends $pb.GeneratedMessage {
  factory SignalEnvelope({
    $core.String? source,
    $core.String? type,
    $core.String? publisher,
    $fixnum.Int64? sequence,
    $core.List<$core.int>? payload,
    $fixnum.Int64? serverTimeMs,
  }) {
    final result = create();
    if (source != null) result.source = source;
    if (type != null) result.type = type;
    if (publisher != null) result.publisher = publisher;
    if (sequence != null) result.sequence = sequence;
    if (payload != null) result.payload = payload;
    if (serverTimeMs != null) result.serverTimeMs = serverTimeMs;
    return result;
  }

  SignalEnvelope._();

  factory SignalEnvelope.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory SignalEnvelope.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'SignalEnvelope',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOS(1, _omitFieldNames ? '' : 'source')
    ..aOS(2, _omitFieldNames ? '' : 'type')
    ..aOS(3, _omitFieldNames ? '' : 'publisher')
    ..aInt64(4, _omitFieldNames ? '' : 'sequence')
    ..a<$core.List<$core.int>>(
        5, _omitFieldNames ? '' : 'payload', $pb.PbFieldType.OY)
    ..aInt64(6, _omitFieldNames ? '' : 'serverTimeMs')
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  SignalEnvelope clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  SignalEnvelope copyWith(void Function(SignalEnvelope) updates) =>
      super.copyWith((message) => updates(message as SignalEnvelope))
          as SignalEnvelope;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static SignalEnvelope create() => SignalEnvelope._();
  @$core.override
  SignalEnvelope createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static SignalEnvelope getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<SignalEnvelope>(create);
  static SignalEnvelope? _defaultInstance;

  @$pb.TagNumber(1)
  $core.String get source => $_getSZ(0);
  @$pb.TagNumber(1)
  set source($core.String value) => $_setString(0, value);
  @$pb.TagNumber(1)
  $core.bool hasSource() => $_has(0);
  @$pb.TagNumber(1)
  void clearSource() => $_clearField(1);

  @$pb.TagNumber(2)
  $core.String get type => $_getSZ(1);
  @$pb.TagNumber(2)
  set type($core.String value) => $_setString(1, value);
  @$pb.TagNumber(2)
  $core.bool hasType() => $_has(1);
  @$pb.TagNumber(2)
  void clearType() => $_clearField(2);

  @$pb.TagNumber(3)
  $core.String get publisher => $_getSZ(2);
  @$pb.TagNumber(3)
  set publisher($core.String value) => $_setString(2, value);
  @$pb.TagNumber(3)
  $core.bool hasPublisher() => $_has(2);
  @$pb.TagNumber(3)
  void clearPublisher() => $_clearField(3);

  @$pb.TagNumber(4)
  $fixnum.Int64 get sequence => $_getI64(3);
  @$pb.TagNumber(4)
  set sequence($fixnum.Int64 value) => $_setInt64(3, value);
  @$pb.TagNumber(4)
  $core.bool hasSequence() => $_has(3);
  @$pb.TagNumber(4)
  void clearSequence() => $_clearField(4);

  @$pb.TagNumber(5)
  $core.List<$core.int> get payload => $_getN(4);
  @$pb.TagNumber(5)
  set payload($core.List<$core.int> value) => $_setBytes(4, value);
  @$pb.TagNumber(5)
  $core.bool hasPayload() => $_has(4);
  @$pb.TagNumber(5)
  void clearPayload() => $_clearField(5);

  @$pb.TagNumber(6)
  $fixnum.Int64 get serverTimeMs => $_getI64(5);
  @$pb.TagNumber(6)
  set serverTimeMs($fixnum.Int64 value) => $_setInt64(5, value);
  @$pb.TagNumber(6)
  $core.bool hasServerTimeMs() => $_has(5);
  @$pb.TagNumber(6)
  void clearServerTimeMs() => $_clearField(6);
}

class NeuronStateRequest extends $pb.GeneratedMessage {
  factory NeuronStateRequest({
    $core.String? brainId,
    $core.String? contract,
    $core.String? key,
  }) {
    final result = create();
    if (brainId != null) result.brainId = brainId;
    if (contract != null) result.contract = contract;
    if (key != null) result.key = key;
    return result;
  }

  NeuronStateRequest._();

  factory NeuronStateRequest.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory NeuronStateRequest.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'NeuronStateRequest',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOS(1, _omitFieldNames ? '' : 'brainId')
    ..aOS(2, _omitFieldNames ? '' : 'contract')
    ..aOS(3, _omitFieldNames ? '' : 'key')
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  NeuronStateRequest clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  NeuronStateRequest copyWith(void Function(NeuronStateRequest) updates) =>
      super.copyWith((message) => updates(message as NeuronStateRequest))
          as NeuronStateRequest;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static NeuronStateRequest create() => NeuronStateRequest._();
  @$core.override
  NeuronStateRequest createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static NeuronStateRequest getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<NeuronStateRequest>(create);
  static NeuronStateRequest? _defaultInstance;

  @$pb.TagNumber(1)
  $core.String get brainId => $_getSZ(0);
  @$pb.TagNumber(1)
  set brainId($core.String value) => $_setString(0, value);
  @$pb.TagNumber(1)
  $core.bool hasBrainId() => $_has(0);
  @$pb.TagNumber(1)
  void clearBrainId() => $_clearField(1);

  @$pb.TagNumber(2)
  $core.String get contract => $_getSZ(1);
  @$pb.TagNumber(2)
  set contract($core.String value) => $_setString(1, value);
  @$pb.TagNumber(2)
  $core.bool hasContract() => $_has(1);
  @$pb.TagNumber(2)
  void clearContract() => $_clearField(2);

  @$pb.TagNumber(3)
  $core.String get key => $_getSZ(2);
  @$pb.TagNumber(3)
  set key($core.String value) => $_setString(2, value);
  @$pb.TagNumber(3)
  $core.bool hasKey() => $_has(2);
  @$pb.TagNumber(3)
  void clearKey() => $_clearField(3);
}

class NeuronStateReply extends $pb.GeneratedMessage {
  factory NeuronStateReply({
    $core.List<$core.int>? stateJson,
  }) {
    final result = create();
    if (stateJson != null) result.stateJson = stateJson;
    return result;
  }

  NeuronStateReply._();

  factory NeuronStateReply.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory NeuronStateReply.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'NeuronStateReply',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..a<$core.List<$core.int>>(
        1, _omitFieldNames ? '' : 'stateJson', $pb.PbFieldType.OY)
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  NeuronStateReply clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  NeuronStateReply copyWith(void Function(NeuronStateReply) updates) =>
      super.copyWith((message) => updates(message as NeuronStateReply))
          as NeuronStateReply;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static NeuronStateReply create() => NeuronStateReply._();
  @$core.override
  NeuronStateReply createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static NeuronStateReply getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<NeuronStateReply>(create);
  static NeuronStateReply? _defaultInstance;

  @$pb.TagNumber(1)
  $core.List<$core.int> get stateJson => $_getN(0);
  @$pb.TagNumber(1)
  set stateJson($core.List<$core.int> value) => $_setBytes(0, value);
  @$pb.TagNumber(1)
  $core.bool hasStateJson() => $_has(0);
  @$pb.TagNumber(1)
  void clearStateJson() => $_clearField(1);
}

class StreamBrainActivityRequest extends $pb.GeneratedMessage {
  factory StreamBrainActivityRequest({
    $core.String? brainId,
    $core.bool? includeTier2Constellations,
    $core.int? replaySeconds,
  }) {
    final result = create();
    if (brainId != null) result.brainId = brainId;
    if (includeTier2Constellations != null)
      result.includeTier2Constellations = includeTier2Constellations;
    if (replaySeconds != null) result.replaySeconds = replaySeconds;
    return result;
  }

  StreamBrainActivityRequest._();

  factory StreamBrainActivityRequest.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory StreamBrainActivityRequest.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'StreamBrainActivityRequest',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOS(1, _omitFieldNames ? '' : 'brainId')
    ..aOB(2, _omitFieldNames ? '' : 'includeTier2Constellations')
    ..aI(3, _omitFieldNames ? '' : 'replaySeconds')
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  StreamBrainActivityRequest clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  StreamBrainActivityRequest copyWith(
          void Function(StreamBrainActivityRequest) updates) =>
      super.copyWith(
              (message) => updates(message as StreamBrainActivityRequest))
          as StreamBrainActivityRequest;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static StreamBrainActivityRequest create() => StreamBrainActivityRequest._();
  @$core.override
  StreamBrainActivityRequest createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static StreamBrainActivityRequest getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<StreamBrainActivityRequest>(create);
  static StreamBrainActivityRequest? _defaultInstance;

  @$pb.TagNumber(1)
  $core.String get brainId => $_getSZ(0);
  @$pb.TagNumber(1)
  set brainId($core.String value) => $_setString(0, value);
  @$pb.TagNumber(1)
  $core.bool hasBrainId() => $_has(0);
  @$pb.TagNumber(1)
  void clearBrainId() => $_clearField(1);

  @$pb.TagNumber(2)
  $core.bool get includeTier2Constellations => $_getBF(1);
  @$pb.TagNumber(2)
  set includeTier2Constellations($core.bool value) => $_setBool(1, value);
  @$pb.TagNumber(2)
  $core.bool hasIncludeTier2Constellations() => $_has(1);
  @$pb.TagNumber(2)
  void clearIncludeTier2Constellations() => $_clearField(2);

  @$pb.TagNumber(3)
  $core.int get replaySeconds => $_getIZ(2);
  @$pb.TagNumber(3)
  set replaySeconds($core.int value) => $_setSignedInt32(2, value);
  @$pb.TagNumber(3)
  $core.bool hasReplaySeconds() => $_has(2);
  @$pb.TagNumber(3)
  void clearReplaySeconds() => $_clearField(3);
}

class BrainNodeProto extends $pb.GeneratedMessage {
  factory BrainNodeProto({
    $core.String? id,
    $core.String? label,
    $core.String? kind,
    $core.int? tier,
    $core.String? lobeId,
    $core.String? contractOrType,
    $core.double? weight,
    $core.bool? active,
    $core.String? knotModality,
    $core.bool? isStablePattern,
  }) {
    final result = create();
    if (id != null) result.id = id;
    if (label != null) result.label = label;
    if (kind != null) result.kind = kind;
    if (tier != null) result.tier = tier;
    if (lobeId != null) result.lobeId = lobeId;
    if (contractOrType != null) result.contractOrType = contractOrType;
    if (weight != null) result.weight = weight;
    if (active != null) result.active = active;
    if (knotModality != null) result.knotModality = knotModality;
    if (isStablePattern != null) result.isStablePattern = isStablePattern;
    return result;
  }

  BrainNodeProto._();

  factory BrainNodeProto.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory BrainNodeProto.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'BrainNodeProto',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOS(1, _omitFieldNames ? '' : 'id')
    ..aOS(2, _omitFieldNames ? '' : 'label')
    ..aOS(3, _omitFieldNames ? '' : 'kind')
    ..aI(4, _omitFieldNames ? '' : 'tier')
    ..aOS(5, _omitFieldNames ? '' : 'lobeId')
    ..aOS(6, _omitFieldNames ? '' : 'contractOrType')
    ..aD(7, _omitFieldNames ? '' : 'weight')
    ..aOB(8, _omitFieldNames ? '' : 'active')
    ..aOS(9, _omitFieldNames ? '' : 'knotModality')
    ..aOB(10, _omitFieldNames ? '' : 'isStablePattern')
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  BrainNodeProto clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  BrainNodeProto copyWith(void Function(BrainNodeProto) updates) =>
      super.copyWith((message) => updates(message as BrainNodeProto))
          as BrainNodeProto;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static BrainNodeProto create() => BrainNodeProto._();
  @$core.override
  BrainNodeProto createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static BrainNodeProto getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<BrainNodeProto>(create);
  static BrainNodeProto? _defaultInstance;

  @$pb.TagNumber(1)
  $core.String get id => $_getSZ(0);
  @$pb.TagNumber(1)
  set id($core.String value) => $_setString(0, value);
  @$pb.TagNumber(1)
  $core.bool hasId() => $_has(0);
  @$pb.TagNumber(1)
  void clearId() => $_clearField(1);

  @$pb.TagNumber(2)
  $core.String get label => $_getSZ(1);
  @$pb.TagNumber(2)
  set label($core.String value) => $_setString(1, value);
  @$pb.TagNumber(2)
  $core.bool hasLabel() => $_has(1);
  @$pb.TagNumber(2)
  void clearLabel() => $_clearField(2);

  @$pb.TagNumber(3)
  $core.String get kind => $_getSZ(2);
  @$pb.TagNumber(3)
  set kind($core.String value) => $_setString(2, value);
  @$pb.TagNumber(3)
  $core.bool hasKind() => $_has(2);
  @$pb.TagNumber(3)
  void clearKind() => $_clearField(3);

  @$pb.TagNumber(4)
  $core.int get tier => $_getIZ(3);
  @$pb.TagNumber(4)
  set tier($core.int value) => $_setSignedInt32(3, value);
  @$pb.TagNumber(4)
  $core.bool hasTier() => $_has(3);
  @$pb.TagNumber(4)
  void clearTier() => $_clearField(4);

  @$pb.TagNumber(5)
  $core.String get lobeId => $_getSZ(4);
  @$pb.TagNumber(5)
  set lobeId($core.String value) => $_setString(4, value);
  @$pb.TagNumber(5)
  $core.bool hasLobeId() => $_has(4);
  @$pb.TagNumber(5)
  void clearLobeId() => $_clearField(5);

  @$pb.TagNumber(6)
  $core.String get contractOrType => $_getSZ(5);
  @$pb.TagNumber(6)
  set contractOrType($core.String value) => $_setString(5, value);
  @$pb.TagNumber(6)
  $core.bool hasContractOrType() => $_has(5);
  @$pb.TagNumber(6)
  void clearContractOrType() => $_clearField(6);

  @$pb.TagNumber(7)
  $core.double get weight => $_getN(6);
  @$pb.TagNumber(7)
  set weight($core.double value) => $_setDouble(6, value);
  @$pb.TagNumber(7)
  $core.bool hasWeight() => $_has(6);
  @$pb.TagNumber(7)
  void clearWeight() => $_clearField(7);

  @$pb.TagNumber(8)
  $core.bool get active => $_getBF(7);
  @$pb.TagNumber(8)
  set active($core.bool value) => $_setBool(7, value);
  @$pb.TagNumber(8)
  $core.bool hasActive() => $_has(7);
  @$pb.TagNumber(8)
  void clearActive() => $_clearField(8);

  @$pb.TagNumber(9)
  $core.String get knotModality => $_getSZ(8);
  @$pb.TagNumber(9)
  set knotModality($core.String value) => $_setString(8, value);
  @$pb.TagNumber(9)
  $core.bool hasKnotModality() => $_has(8);
  @$pb.TagNumber(9)
  void clearKnotModality() => $_clearField(9);

  @$pb.TagNumber(10)
  $core.bool get isStablePattern => $_getBF(9);
  @$pb.TagNumber(10)
  set isStablePattern($core.bool value) => $_setBool(9, value);
  @$pb.TagNumber(10)
  $core.bool hasIsStablePattern() => $_has(9);
  @$pb.TagNumber(10)
  void clearIsStablePattern() => $_clearField(10);
}

class BrainEdgeProto extends $pb.GeneratedMessage {
  factory BrainEdgeProto({
    $core.String? id,
    $core.String? sourceId,
    $core.String? targetId,
    $core.String? kind,
    $core.String? label,
    $core.double? weight,
  }) {
    final result = create();
    if (id != null) result.id = id;
    if (sourceId != null) result.sourceId = sourceId;
    if (targetId != null) result.targetId = targetId;
    if (kind != null) result.kind = kind;
    if (label != null) result.label = label;
    if (weight != null) result.weight = weight;
    return result;
  }

  BrainEdgeProto._();

  factory BrainEdgeProto.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory BrainEdgeProto.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'BrainEdgeProto',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOS(1, _omitFieldNames ? '' : 'id')
    ..aOS(2, _omitFieldNames ? '' : 'sourceId')
    ..aOS(3, _omitFieldNames ? '' : 'targetId')
    ..aOS(4, _omitFieldNames ? '' : 'kind')
    ..aOS(5, _omitFieldNames ? '' : 'label')
    ..aD(6, _omitFieldNames ? '' : 'weight')
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  BrainEdgeProto clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  BrainEdgeProto copyWith(void Function(BrainEdgeProto) updates) =>
      super.copyWith((message) => updates(message as BrainEdgeProto))
          as BrainEdgeProto;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static BrainEdgeProto create() => BrainEdgeProto._();
  @$core.override
  BrainEdgeProto createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static BrainEdgeProto getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<BrainEdgeProto>(create);
  static BrainEdgeProto? _defaultInstance;

  @$pb.TagNumber(1)
  $core.String get id => $_getSZ(0);
  @$pb.TagNumber(1)
  set id($core.String value) => $_setString(0, value);
  @$pb.TagNumber(1)
  $core.bool hasId() => $_has(0);
  @$pb.TagNumber(1)
  void clearId() => $_clearField(1);

  @$pb.TagNumber(2)
  $core.String get sourceId => $_getSZ(1);
  @$pb.TagNumber(2)
  set sourceId($core.String value) => $_setString(1, value);
  @$pb.TagNumber(2)
  $core.bool hasSourceId() => $_has(1);
  @$pb.TagNumber(2)
  void clearSourceId() => $_clearField(2);

  @$pb.TagNumber(3)
  $core.String get targetId => $_getSZ(2);
  @$pb.TagNumber(3)
  set targetId($core.String value) => $_setString(2, value);
  @$pb.TagNumber(3)
  $core.bool hasTargetId() => $_has(2);
  @$pb.TagNumber(3)
  void clearTargetId() => $_clearField(3);

  @$pb.TagNumber(4)
  $core.String get kind => $_getSZ(3);
  @$pb.TagNumber(4)
  set kind($core.String value) => $_setString(3, value);
  @$pb.TagNumber(4)
  $core.bool hasKind() => $_has(3);
  @$pb.TagNumber(4)
  void clearKind() => $_clearField(4);

  @$pb.TagNumber(5)
  $core.String get label => $_getSZ(4);
  @$pb.TagNumber(5)
  set label($core.String value) => $_setString(4, value);
  @$pb.TagNumber(5)
  $core.bool hasLabel() => $_has(4);
  @$pb.TagNumber(5)
  void clearLabel() => $_clearField(5);

  @$pb.TagNumber(6)
  $core.double get weight => $_getN(5);
  @$pb.TagNumber(6)
  set weight($core.double value) => $_setDouble(5, value);
  @$pb.TagNumber(6)
  $core.bool hasWeight() => $_has(5);
  @$pb.TagNumber(6)
  void clearWeight() => $_clearField(6);
}

class BrainVizObservatorySummaryProto extends $pb.GeneratedMessage {
  factory BrainVizObservatorySummaryProto({
    $core.double? system1OffloadPercent,
    $core.double? fractalDimension,
    $core.int? promotedRuleCount,
    $core.int? knotCount,
    $core.double? meanGateLatencyMs,
    $core.String? pinVaultStatus,
    $core.int? activeCompartments,
    $core.int? parkedCompartments,
    $core.double? poolRamUsedMb,
    $core.double? poolRamLimitMb,
    $core.String? replicaStatus,
    $core.String? activeReplica,
  }) {
    final result = create();
    if (system1OffloadPercent != null)
      result.system1OffloadPercent = system1OffloadPercent;
    if (fractalDimension != null) result.fractalDimension = fractalDimension;
    if (promotedRuleCount != null) result.promotedRuleCount = promotedRuleCount;
    if (knotCount != null) result.knotCount = knotCount;
    if (meanGateLatencyMs != null) result.meanGateLatencyMs = meanGateLatencyMs;
    if (pinVaultStatus != null) result.pinVaultStatus = pinVaultStatus;
    if (activeCompartments != null)
      result.activeCompartments = activeCompartments;
    if (parkedCompartments != null)
      result.parkedCompartments = parkedCompartments;
    if (poolRamUsedMb != null) result.poolRamUsedMb = poolRamUsedMb;
    if (poolRamLimitMb != null) result.poolRamLimitMb = poolRamLimitMb;
    if (replicaStatus != null) result.replicaStatus = replicaStatus;
    if (activeReplica != null) result.activeReplica = activeReplica;
    return result;
  }

  BrainVizObservatorySummaryProto._();

  factory BrainVizObservatorySummaryProto.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory BrainVizObservatorySummaryProto.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'BrainVizObservatorySummaryProto',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aD(1, _omitFieldNames ? '' : 'system1OffloadPercent')
    ..aD(2, _omitFieldNames ? '' : 'fractalDimension')
    ..aI(3, _omitFieldNames ? '' : 'promotedRuleCount')
    ..aI(4, _omitFieldNames ? '' : 'knotCount')
    ..aD(5, _omitFieldNames ? '' : 'meanGateLatencyMs')
    ..aOS(6, _omitFieldNames ? '' : 'pinVaultStatus')
    ..aI(7, _omitFieldNames ? '' : 'activeCompartments')
    ..aI(8, _omitFieldNames ? '' : 'parkedCompartments')
    ..aD(9, _omitFieldNames ? '' : 'poolRamUsedMb')
    ..aD(10, _omitFieldNames ? '' : 'poolRamLimitMb')
    ..aOS(11, _omitFieldNames ? '' : 'replicaStatus')
    ..aOS(12, _omitFieldNames ? '' : 'activeReplica')
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  BrainVizObservatorySummaryProto clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  BrainVizObservatorySummaryProto copyWith(
          void Function(BrainVizObservatorySummaryProto) updates) =>
      super.copyWith(
              (message) => updates(message as BrainVizObservatorySummaryProto))
          as BrainVizObservatorySummaryProto;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static BrainVizObservatorySummaryProto create() =>
      BrainVizObservatorySummaryProto._();
  @$core.override
  BrainVizObservatorySummaryProto createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static BrainVizObservatorySummaryProto getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<BrainVizObservatorySummaryProto>(
          create);
  static BrainVizObservatorySummaryProto? _defaultInstance;

  @$pb.TagNumber(1)
  $core.double get system1OffloadPercent => $_getN(0);
  @$pb.TagNumber(1)
  set system1OffloadPercent($core.double value) => $_setDouble(0, value);
  @$pb.TagNumber(1)
  $core.bool hasSystem1OffloadPercent() => $_has(0);
  @$pb.TagNumber(1)
  void clearSystem1OffloadPercent() => $_clearField(1);

  @$pb.TagNumber(2)
  $core.double get fractalDimension => $_getN(1);
  @$pb.TagNumber(2)
  set fractalDimension($core.double value) => $_setDouble(1, value);
  @$pb.TagNumber(2)
  $core.bool hasFractalDimension() => $_has(1);
  @$pb.TagNumber(2)
  void clearFractalDimension() => $_clearField(2);

  @$pb.TagNumber(3)
  $core.int get promotedRuleCount => $_getIZ(2);
  @$pb.TagNumber(3)
  set promotedRuleCount($core.int value) => $_setSignedInt32(2, value);
  @$pb.TagNumber(3)
  $core.bool hasPromotedRuleCount() => $_has(2);
  @$pb.TagNumber(3)
  void clearPromotedRuleCount() => $_clearField(3);

  @$pb.TagNumber(4)
  $core.int get knotCount => $_getIZ(3);
  @$pb.TagNumber(4)
  set knotCount($core.int value) => $_setSignedInt32(3, value);
  @$pb.TagNumber(4)
  $core.bool hasKnotCount() => $_has(3);
  @$pb.TagNumber(4)
  void clearKnotCount() => $_clearField(4);

  @$pb.TagNumber(5)
  $core.double get meanGateLatencyMs => $_getN(4);
  @$pb.TagNumber(5)
  set meanGateLatencyMs($core.double value) => $_setDouble(4, value);
  @$pb.TagNumber(5)
  $core.bool hasMeanGateLatencyMs() => $_has(4);
  @$pb.TagNumber(5)
  void clearMeanGateLatencyMs() => $_clearField(5);

  @$pb.TagNumber(6)
  $core.String get pinVaultStatus => $_getSZ(5);
  @$pb.TagNumber(6)
  set pinVaultStatus($core.String value) => $_setString(5, value);
  @$pb.TagNumber(6)
  $core.bool hasPinVaultStatus() => $_has(5);
  @$pb.TagNumber(6)
  void clearPinVaultStatus() => $_clearField(6);

  @$pb.TagNumber(7)
  $core.int get activeCompartments => $_getIZ(6);
  @$pb.TagNumber(7)
  set activeCompartments($core.int value) => $_setSignedInt32(6, value);
  @$pb.TagNumber(7)
  $core.bool hasActiveCompartments() => $_has(6);
  @$pb.TagNumber(7)
  void clearActiveCompartments() => $_clearField(7);

  @$pb.TagNumber(8)
  $core.int get parkedCompartments => $_getIZ(7);
  @$pb.TagNumber(8)
  set parkedCompartments($core.int value) => $_setSignedInt32(7, value);
  @$pb.TagNumber(8)
  $core.bool hasParkedCompartments() => $_has(7);
  @$pb.TagNumber(8)
  void clearParkedCompartments() => $_clearField(8);

  @$pb.TagNumber(9)
  $core.double get poolRamUsedMb => $_getN(8);
  @$pb.TagNumber(9)
  set poolRamUsedMb($core.double value) => $_setDouble(8, value);
  @$pb.TagNumber(9)
  $core.bool hasPoolRamUsedMb() => $_has(8);
  @$pb.TagNumber(9)
  void clearPoolRamUsedMb() => $_clearField(9);

  @$pb.TagNumber(10)
  $core.double get poolRamLimitMb => $_getN(9);
  @$pb.TagNumber(10)
  set poolRamLimitMb($core.double value) => $_setDouble(9, value);
  @$pb.TagNumber(10)
  $core.bool hasPoolRamLimitMb() => $_has(9);
  @$pb.TagNumber(10)
  void clearPoolRamLimitMb() => $_clearField(10);

  @$pb.TagNumber(11)
  $core.String get replicaStatus => $_getSZ(10);
  @$pb.TagNumber(11)
  set replicaStatus($core.String value) => $_setString(10, value);
  @$pb.TagNumber(11)
  $core.bool hasReplicaStatus() => $_has(10);
  @$pb.TagNumber(11)
  void clearReplicaStatus() => $_clearField(11);

  @$pb.TagNumber(12)
  $core.String get activeReplica => $_getSZ(11);
  @$pb.TagNumber(12)
  set activeReplica($core.String value) => $_setString(11, value);
  @$pb.TagNumber(12)
  $core.bool hasActiveReplica() => $_has(11);
  @$pb.TagNumber(12)
  void clearActiveReplica() => $_clearField(12);
}

class BrainGraphSnapshotProto extends $pb.GeneratedMessage {
  factory BrainGraphSnapshotProto({
    $core.Iterable<BrainNodeProto>? nodes,
    $core.Iterable<BrainEdgeProto>? edges,
    $fixnum.Int64? serverTimeMs,
    BrainVizObservatorySummaryProto? observatory,
  }) {
    final result = create();
    if (nodes != null) result.nodes.addAll(nodes);
    if (edges != null) result.edges.addAll(edges);
    if (serverTimeMs != null) result.serverTimeMs = serverTimeMs;
    if (observatory != null) result.observatory = observatory;
    return result;
  }

  BrainGraphSnapshotProto._();

  factory BrainGraphSnapshotProto.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory BrainGraphSnapshotProto.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'BrainGraphSnapshotProto',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..pPM<BrainNodeProto>(1, _omitFieldNames ? '' : 'nodes',
        subBuilder: BrainNodeProto.create)
    ..pPM<BrainEdgeProto>(2, _omitFieldNames ? '' : 'edges',
        subBuilder: BrainEdgeProto.create)
    ..aInt64(3, _omitFieldNames ? '' : 'serverTimeMs')
    ..aOM<BrainVizObservatorySummaryProto>(
        6, _omitFieldNames ? '' : 'observatory',
        subBuilder: BrainVizObservatorySummaryProto.create)
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  BrainGraphSnapshotProto clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  BrainGraphSnapshotProto copyWith(
          void Function(BrainGraphSnapshotProto) updates) =>
      super.copyWith((message) => updates(message as BrainGraphSnapshotProto))
          as BrainGraphSnapshotProto;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static BrainGraphSnapshotProto create() => BrainGraphSnapshotProto._();
  @$core.override
  BrainGraphSnapshotProto createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static BrainGraphSnapshotProto getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<BrainGraphSnapshotProto>(create);
  static BrainGraphSnapshotProto? _defaultInstance;

  @$pb.TagNumber(1)
  $pb.PbList<BrainNodeProto> get nodes => $_getList(0);

  @$pb.TagNumber(2)
  $pb.PbList<BrainEdgeProto> get edges => $_getList(1);

  @$pb.TagNumber(3)
  $fixnum.Int64 get serverTimeMs => $_getI64(2);
  @$pb.TagNumber(3)
  set serverTimeMs($fixnum.Int64 value) => $_setInt64(2, value);
  @$pb.TagNumber(3)
  $core.bool hasServerTimeMs() => $_has(2);
  @$pb.TagNumber(3)
  void clearServerTimeMs() => $_clearField(3);

  @$pb.TagNumber(6)
  BrainVizObservatorySummaryProto get observatory => $_getN(3);
  @$pb.TagNumber(6)
  set observatory(BrainVizObservatorySummaryProto value) =>
      $_setField(6, value);
  @$pb.TagNumber(6)
  $core.bool hasObservatory() => $_has(3);
  @$pb.TagNumber(6)
  void clearObservatory() => $_clearField(6);
  @$pb.TagNumber(6)
  BrainVizObservatorySummaryProto ensureObservatory() => $_ensure(3);
}

class BrainTopologyDeltaProto extends $pb.GeneratedMessage {
  factory BrainTopologyDeltaProto({
    $core.Iterable<BrainNodeProto>? upsertedNodes,
    $core.Iterable<$core.String>? removedNodeIds,
    $core.Iterable<BrainEdgeProto>? upsertedEdges,
    $core.Iterable<$core.String>? removedEdgeIds,
    $fixnum.Int64? serverTimeMs,
    BrainVizObservatorySummaryProto? observatory,
  }) {
    final result = create();
    if (upsertedNodes != null) result.upsertedNodes.addAll(upsertedNodes);
    if (removedNodeIds != null) result.removedNodeIds.addAll(removedNodeIds);
    if (upsertedEdges != null) result.upsertedEdges.addAll(upsertedEdges);
    if (removedEdgeIds != null) result.removedEdgeIds.addAll(removedEdgeIds);
    if (serverTimeMs != null) result.serverTimeMs = serverTimeMs;
    if (observatory != null) result.observatory = observatory;
    return result;
  }

  BrainTopologyDeltaProto._();

  factory BrainTopologyDeltaProto.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory BrainTopologyDeltaProto.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'BrainTopologyDeltaProto',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..pPM<BrainNodeProto>(1, _omitFieldNames ? '' : 'upsertedNodes',
        subBuilder: BrainNodeProto.create)
    ..pPS(2, _omitFieldNames ? '' : 'removedNodeIds')
    ..pPM<BrainEdgeProto>(3, _omitFieldNames ? '' : 'upsertedEdges',
        subBuilder: BrainEdgeProto.create)
    ..pPS(4, _omitFieldNames ? '' : 'removedEdgeIds')
    ..aInt64(5, _omitFieldNames ? '' : 'serverTimeMs')
    ..aOM<BrainVizObservatorySummaryProto>(
        6, _omitFieldNames ? '' : 'observatory',
        subBuilder: BrainVizObservatorySummaryProto.create)
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  BrainTopologyDeltaProto clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  BrainTopologyDeltaProto copyWith(
          void Function(BrainTopologyDeltaProto) updates) =>
      super.copyWith((message) => updates(message as BrainTopologyDeltaProto))
          as BrainTopologyDeltaProto;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static BrainTopologyDeltaProto create() => BrainTopologyDeltaProto._();
  @$core.override
  BrainTopologyDeltaProto createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static BrainTopologyDeltaProto getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<BrainTopologyDeltaProto>(create);
  static BrainTopologyDeltaProto? _defaultInstance;

  @$pb.TagNumber(1)
  $pb.PbList<BrainNodeProto> get upsertedNodes => $_getList(0);

  @$pb.TagNumber(2)
  $pb.PbList<$core.String> get removedNodeIds => $_getList(1);

  @$pb.TagNumber(3)
  $pb.PbList<BrainEdgeProto> get upsertedEdges => $_getList(2);

  @$pb.TagNumber(4)
  $pb.PbList<$core.String> get removedEdgeIds => $_getList(3);

  @$pb.TagNumber(5)
  $fixnum.Int64 get serverTimeMs => $_getI64(4);
  @$pb.TagNumber(5)
  set serverTimeMs($fixnum.Int64 value) => $_setInt64(4, value);
  @$pb.TagNumber(5)
  $core.bool hasServerTimeMs() => $_has(4);
  @$pb.TagNumber(5)
  void clearServerTimeMs() => $_clearField(5);

  @$pb.TagNumber(6)
  BrainVizObservatorySummaryProto get observatory => $_getN(5);
  @$pb.TagNumber(6)
  set observatory(BrainVizObservatorySummaryProto value) =>
      $_setField(6, value);
  @$pb.TagNumber(6)
  $core.bool hasObservatory() => $_has(5);
  @$pb.TagNumber(6)
  void clearObservatory() => $_clearField(6);
  @$pb.TagNumber(6)
  BrainVizObservatorySummaryProto ensureObservatory() => $_ensure(5);
}

class SignalFlightProto extends $pb.GeneratedMessage {
  factory SignalFlightProto({
    $core.String? id,
    $core.String? kind,
    $core.String? sourceId,
    $core.String? targetId,
    $core.String? label,
    $core.String? traceId,
    $fixnum.Int64? durationUs,
    $core.bool? isError,
    $fixnum.Int64? timestampMs,
  }) {
    final result = create();
    if (id != null) result.id = id;
    if (kind != null) result.kind = kind;
    if (sourceId != null) result.sourceId = sourceId;
    if (targetId != null) result.targetId = targetId;
    if (label != null) result.label = label;
    if (traceId != null) result.traceId = traceId;
    if (durationUs != null) result.durationUs = durationUs;
    if (isError != null) result.isError = isError;
    if (timestampMs != null) result.timestampMs = timestampMs;
    return result;
  }

  SignalFlightProto._();

  factory SignalFlightProto.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory SignalFlightProto.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'SignalFlightProto',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOS(1, _omitFieldNames ? '' : 'id')
    ..aOS(2, _omitFieldNames ? '' : 'kind')
    ..aOS(3, _omitFieldNames ? '' : 'sourceId')
    ..aOS(4, _omitFieldNames ? '' : 'targetId')
    ..aOS(5, _omitFieldNames ? '' : 'label')
    ..aOS(6, _omitFieldNames ? '' : 'traceId')
    ..aInt64(7, _omitFieldNames ? '' : 'durationUs')
    ..aOB(8, _omitFieldNames ? '' : 'isError')
    ..aInt64(9, _omitFieldNames ? '' : 'timestampMs')
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  SignalFlightProto clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  SignalFlightProto copyWith(void Function(SignalFlightProto) updates) =>
      super.copyWith((message) => updates(message as SignalFlightProto))
          as SignalFlightProto;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static SignalFlightProto create() => SignalFlightProto._();
  @$core.override
  SignalFlightProto createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static SignalFlightProto getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<SignalFlightProto>(create);
  static SignalFlightProto? _defaultInstance;

  @$pb.TagNumber(1)
  $core.String get id => $_getSZ(0);
  @$pb.TagNumber(1)
  set id($core.String value) => $_setString(0, value);
  @$pb.TagNumber(1)
  $core.bool hasId() => $_has(0);
  @$pb.TagNumber(1)
  void clearId() => $_clearField(1);

  @$pb.TagNumber(2)
  $core.String get kind => $_getSZ(1);
  @$pb.TagNumber(2)
  set kind($core.String value) => $_setString(1, value);
  @$pb.TagNumber(2)
  $core.bool hasKind() => $_has(1);
  @$pb.TagNumber(2)
  void clearKind() => $_clearField(2);

  @$pb.TagNumber(3)
  $core.String get sourceId => $_getSZ(2);
  @$pb.TagNumber(3)
  set sourceId($core.String value) => $_setString(2, value);
  @$pb.TagNumber(3)
  $core.bool hasSourceId() => $_has(2);
  @$pb.TagNumber(3)
  void clearSourceId() => $_clearField(3);

  @$pb.TagNumber(4)
  $core.String get targetId => $_getSZ(3);
  @$pb.TagNumber(4)
  set targetId($core.String value) => $_setString(3, value);
  @$pb.TagNumber(4)
  $core.bool hasTargetId() => $_has(3);
  @$pb.TagNumber(4)
  void clearTargetId() => $_clearField(4);

  @$pb.TagNumber(5)
  $core.String get label => $_getSZ(4);
  @$pb.TagNumber(5)
  set label($core.String value) => $_setString(4, value);
  @$pb.TagNumber(5)
  $core.bool hasLabel() => $_has(4);
  @$pb.TagNumber(5)
  void clearLabel() => $_clearField(5);

  @$pb.TagNumber(6)
  $core.String get traceId => $_getSZ(5);
  @$pb.TagNumber(6)
  set traceId($core.String value) => $_setString(5, value);
  @$pb.TagNumber(6)
  $core.bool hasTraceId() => $_has(5);
  @$pb.TagNumber(6)
  void clearTraceId() => $_clearField(6);

  @$pb.TagNumber(7)
  $fixnum.Int64 get durationUs => $_getI64(6);
  @$pb.TagNumber(7)
  set durationUs($fixnum.Int64 value) => $_setInt64(6, value);
  @$pb.TagNumber(7)
  $core.bool hasDurationUs() => $_has(6);
  @$pb.TagNumber(7)
  void clearDurationUs() => $_clearField(7);

  @$pb.TagNumber(8)
  $core.bool get isError => $_getBF(7);
  @$pb.TagNumber(8)
  set isError($core.bool value) => $_setBool(7, value);
  @$pb.TagNumber(8)
  $core.bool hasIsError() => $_has(7);
  @$pb.TagNumber(8)
  void clearIsError() => $_clearField(8);

  @$pb.TagNumber(9)
  $fixnum.Int64 get timestampMs => $_getI64(8);
  @$pb.TagNumber(9)
  set timestampMs($fixnum.Int64 value) => $_setInt64(8, value);
  @$pb.TagNumber(9)
  $core.bool hasTimestampMs() => $_has(8);
  @$pb.TagNumber(9)
  void clearTimestampMs() => $_clearField(9);
}

class SignalFlightBatchProto extends $pb.GeneratedMessage {
  factory SignalFlightBatchProto({
    $core.Iterable<SignalFlightProto>? flights,
    $fixnum.Int64? serverTimeMs,
  }) {
    final result = create();
    if (flights != null) result.flights.addAll(flights);
    if (serverTimeMs != null) result.serverTimeMs = serverTimeMs;
    return result;
  }

  SignalFlightBatchProto._();

  factory SignalFlightBatchProto.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory SignalFlightBatchProto.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'SignalFlightBatchProto',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..pPM<SignalFlightProto>(1, _omitFieldNames ? '' : 'flights',
        subBuilder: SignalFlightProto.create)
    ..aInt64(2, _omitFieldNames ? '' : 'serverTimeMs')
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  SignalFlightBatchProto clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  SignalFlightBatchProto copyWith(
          void Function(SignalFlightBatchProto) updates) =>
      super.copyWith((message) => updates(message as SignalFlightBatchProto))
          as SignalFlightBatchProto;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static SignalFlightBatchProto create() => SignalFlightBatchProto._();
  @$core.override
  SignalFlightBatchProto createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static SignalFlightBatchProto getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<SignalFlightBatchProto>(create);
  static SignalFlightBatchProto? _defaultInstance;

  @$pb.TagNumber(1)
  $pb.PbList<SignalFlightProto> get flights => $_getList(0);

  @$pb.TagNumber(2)
  $fixnum.Int64 get serverTimeMs => $_getI64(1);
  @$pb.TagNumber(2)
  set serverTimeMs($fixnum.Int64 value) => $_setInt64(1, value);
  @$pb.TagNumber(2)
  $core.bool hasServerTimeMs() => $_has(1);
  @$pb.TagNumber(2)
  void clearServerTimeMs() => $_clearField(2);
}

enum BrainActivityFrameProto_Payload { snapshot, delta, flights, notSet }

class BrainActivityFrameProto extends $pb.GeneratedMessage {
  factory BrainActivityFrameProto({
    BrainGraphSnapshotProto? snapshot,
    BrainTopologyDeltaProto? delta,
    SignalFlightBatchProto? flights,
  }) {
    final result = create();
    if (snapshot != null) result.snapshot = snapshot;
    if (delta != null) result.delta = delta;
    if (flights != null) result.flights = flights;
    return result;
  }

  BrainActivityFrameProto._();

  factory BrainActivityFrameProto.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory BrainActivityFrameProto.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static const $core.Map<$core.int, BrainActivityFrameProto_Payload>
      _BrainActivityFrameProto_PayloadByTag = {
    1: BrainActivityFrameProto_Payload.snapshot,
    2: BrainActivityFrameProto_Payload.delta,
    3: BrainActivityFrameProto_Payload.flights,
    0: BrainActivityFrameProto_Payload.notSet
  };
  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'BrainActivityFrameProto',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..oo(0, [1, 2, 3])
    ..aOM<BrainGraphSnapshotProto>(1, _omitFieldNames ? '' : 'snapshot',
        subBuilder: BrainGraphSnapshotProto.create)
    ..aOM<BrainTopologyDeltaProto>(2, _omitFieldNames ? '' : 'delta',
        subBuilder: BrainTopologyDeltaProto.create)
    ..aOM<SignalFlightBatchProto>(3, _omitFieldNames ? '' : 'flights',
        subBuilder: SignalFlightBatchProto.create)
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  BrainActivityFrameProto clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  BrainActivityFrameProto copyWith(
          void Function(BrainActivityFrameProto) updates) =>
      super.copyWith((message) => updates(message as BrainActivityFrameProto))
          as BrainActivityFrameProto;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static BrainActivityFrameProto create() => BrainActivityFrameProto._();
  @$core.override
  BrainActivityFrameProto createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static BrainActivityFrameProto getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<BrainActivityFrameProto>(create);
  static BrainActivityFrameProto? _defaultInstance;

  @$pb.TagNumber(1)
  @$pb.TagNumber(2)
  @$pb.TagNumber(3)
  BrainActivityFrameProto_Payload whichPayload() =>
      _BrainActivityFrameProto_PayloadByTag[$_whichOneof(0)]!;
  @$pb.TagNumber(1)
  @$pb.TagNumber(2)
  @$pb.TagNumber(3)
  void clearPayload() => $_clearField($_whichOneof(0));

  @$pb.TagNumber(1)
  BrainGraphSnapshotProto get snapshot => $_getN(0);
  @$pb.TagNumber(1)
  set snapshot(BrainGraphSnapshotProto value) => $_setField(1, value);
  @$pb.TagNumber(1)
  $core.bool hasSnapshot() => $_has(0);
  @$pb.TagNumber(1)
  void clearSnapshot() => $_clearField(1);
  @$pb.TagNumber(1)
  BrainGraphSnapshotProto ensureSnapshot() => $_ensure(0);

  @$pb.TagNumber(2)
  BrainTopologyDeltaProto get delta => $_getN(1);
  @$pb.TagNumber(2)
  set delta(BrainTopologyDeltaProto value) => $_setField(2, value);
  @$pb.TagNumber(2)
  $core.bool hasDelta() => $_has(1);
  @$pb.TagNumber(2)
  void clearDelta() => $_clearField(2);
  @$pb.TagNumber(2)
  BrainTopologyDeltaProto ensureDelta() => $_ensure(1);

  @$pb.TagNumber(3)
  SignalFlightBatchProto get flights => $_getN(2);
  @$pb.TagNumber(3)
  set flights(SignalFlightBatchProto value) => $_setField(3, value);
  @$pb.TagNumber(3)
  $core.bool hasFlights() => $_has(2);
  @$pb.TagNumber(3)
  void clearFlights() => $_clearField(3);
  @$pb.TagNumber(3)
  SignalFlightBatchProto ensureFlights() => $_ensure(2);
}

class InspectBrainElementRequest extends $pb.GeneratedMessage {
  factory InspectBrainElementRequest({
    $core.String? brainId,
    $core.String? elementId,
    $core.String? elementKind,
    $core.String? traceId,
  }) {
    final result = create();
    if (brainId != null) result.brainId = brainId;
    if (elementId != null) result.elementId = elementId;
    if (elementKind != null) result.elementKind = elementKind;
    if (traceId != null) result.traceId = traceId;
    return result;
  }

  InspectBrainElementRequest._();

  factory InspectBrainElementRequest.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory InspectBrainElementRequest.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'InspectBrainElementRequest',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOS(1, _omitFieldNames ? '' : 'brainId')
    ..aOS(2, _omitFieldNames ? '' : 'elementId')
    ..aOS(3, _omitFieldNames ? '' : 'elementKind')
    ..aOS(4, _omitFieldNames ? '' : 'traceId')
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  InspectBrainElementRequest clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  InspectBrainElementRequest copyWith(
          void Function(InspectBrainElementRequest) updates) =>
      super.copyWith(
              (message) => updates(message as InspectBrainElementRequest))
          as InspectBrainElementRequest;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static InspectBrainElementRequest create() => InspectBrainElementRequest._();
  @$core.override
  InspectBrainElementRequest createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static InspectBrainElementRequest getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<InspectBrainElementRequest>(create);
  static InspectBrainElementRequest? _defaultInstance;

  @$pb.TagNumber(1)
  $core.String get brainId => $_getSZ(0);
  @$pb.TagNumber(1)
  set brainId($core.String value) => $_setString(0, value);
  @$pb.TagNumber(1)
  $core.bool hasBrainId() => $_has(0);
  @$pb.TagNumber(1)
  void clearBrainId() => $_clearField(1);

  @$pb.TagNumber(2)
  $core.String get elementId => $_getSZ(1);
  @$pb.TagNumber(2)
  set elementId($core.String value) => $_setString(1, value);
  @$pb.TagNumber(2)
  $core.bool hasElementId() => $_has(1);
  @$pb.TagNumber(2)
  void clearElementId() => $_clearField(2);

  @$pb.TagNumber(3)
  $core.String get elementKind => $_getSZ(2);
  @$pb.TagNumber(3)
  set elementKind($core.String value) => $_setString(2, value);
  @$pb.TagNumber(3)
  $core.bool hasElementKind() => $_has(2);
  @$pb.TagNumber(3)
  void clearElementKind() => $_clearField(3);

  @$pb.TagNumber(4)
  $core.String get traceId => $_getSZ(3);
  @$pb.TagNumber(4)
  set traceId($core.String value) => $_setString(3, value);
  @$pb.TagNumber(4)
  $core.bool hasTraceId() => $_has(3);
  @$pb.TagNumber(4)
  void clearTraceId() => $_clearField(4);
}

class CausalHopProto extends $pb.GeneratedMessage {
  factory CausalHopProto({
    $core.String? sourceId,
    $core.String? targetId,
    $core.String? kind,
    $core.String? label,
    $fixnum.Int64? durationUs,
    $core.bool? isError,
    $fixnum.Int64? timestampMs,
  }) {
    final result = create();
    if (sourceId != null) result.sourceId = sourceId;
    if (targetId != null) result.targetId = targetId;
    if (kind != null) result.kind = kind;
    if (label != null) result.label = label;
    if (durationUs != null) result.durationUs = durationUs;
    if (isError != null) result.isError = isError;
    if (timestampMs != null) result.timestampMs = timestampMs;
    return result;
  }

  CausalHopProto._();

  factory CausalHopProto.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory CausalHopProto.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'CausalHopProto',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOS(1, _omitFieldNames ? '' : 'sourceId')
    ..aOS(2, _omitFieldNames ? '' : 'targetId')
    ..aOS(3, _omitFieldNames ? '' : 'kind')
    ..aOS(4, _omitFieldNames ? '' : 'label')
    ..aInt64(5, _omitFieldNames ? '' : 'durationUs')
    ..aOB(6, _omitFieldNames ? '' : 'isError')
    ..aInt64(7, _omitFieldNames ? '' : 'timestampMs')
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  CausalHopProto clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  CausalHopProto copyWith(void Function(CausalHopProto) updates) =>
      super.copyWith((message) => updates(message as CausalHopProto))
          as CausalHopProto;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static CausalHopProto create() => CausalHopProto._();
  @$core.override
  CausalHopProto createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static CausalHopProto getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<CausalHopProto>(create);
  static CausalHopProto? _defaultInstance;

  @$pb.TagNumber(1)
  $core.String get sourceId => $_getSZ(0);
  @$pb.TagNumber(1)
  set sourceId($core.String value) => $_setString(0, value);
  @$pb.TagNumber(1)
  $core.bool hasSourceId() => $_has(0);
  @$pb.TagNumber(1)
  void clearSourceId() => $_clearField(1);

  @$pb.TagNumber(2)
  $core.String get targetId => $_getSZ(1);
  @$pb.TagNumber(2)
  set targetId($core.String value) => $_setString(1, value);
  @$pb.TagNumber(2)
  $core.bool hasTargetId() => $_has(1);
  @$pb.TagNumber(2)
  void clearTargetId() => $_clearField(2);

  @$pb.TagNumber(3)
  $core.String get kind => $_getSZ(2);
  @$pb.TagNumber(3)
  set kind($core.String value) => $_setString(2, value);
  @$pb.TagNumber(3)
  $core.bool hasKind() => $_has(2);
  @$pb.TagNumber(3)
  void clearKind() => $_clearField(3);

  @$pb.TagNumber(4)
  $core.String get label => $_getSZ(3);
  @$pb.TagNumber(4)
  set label($core.String value) => $_setString(3, value);
  @$pb.TagNumber(4)
  $core.bool hasLabel() => $_has(3);
  @$pb.TagNumber(4)
  void clearLabel() => $_clearField(4);

  @$pb.TagNumber(5)
  $fixnum.Int64 get durationUs => $_getI64(4);
  @$pb.TagNumber(5)
  set durationUs($fixnum.Int64 value) => $_setInt64(4, value);
  @$pb.TagNumber(5)
  $core.bool hasDurationUs() => $_has(4);
  @$pb.TagNumber(5)
  void clearDurationUs() => $_clearField(5);

  @$pb.TagNumber(6)
  $core.bool get isError => $_getBF(5);
  @$pb.TagNumber(6)
  set isError($core.bool value) => $_setBool(5, value);
  @$pb.TagNumber(6)
  $core.bool hasIsError() => $_has(5);
  @$pb.TagNumber(6)
  void clearIsError() => $_clearField(6);

  @$pb.TagNumber(7)
  $fixnum.Int64 get timestampMs => $_getI64(6);
  @$pb.TagNumber(7)
  set timestampMs($fixnum.Int64 value) => $_setInt64(6, value);
  @$pb.TagNumber(7)
  $core.bool hasTimestampMs() => $_has(6);
  @$pb.TagNumber(7)
  void clearTimestampMs() => $_clearField(7);
}

class InspectBrainElementReply extends $pb.GeneratedMessage {
  factory InspectBrainElementReply({
    $core.String? elementId,
    $core.String? title,
    $core.String? kind,
    $core.String? stateJson,
    $core.String? payloadJson,
    $core.String? csharpSource,
    $core.String? featureSource,
    $core.Iterable<CausalHopProto>? causalChain,
  }) {
    final result = create();
    if (elementId != null) result.elementId = elementId;
    if (title != null) result.title = title;
    if (kind != null) result.kind = kind;
    if (stateJson != null) result.stateJson = stateJson;
    if (payloadJson != null) result.payloadJson = payloadJson;
    if (csharpSource != null) result.csharpSource = csharpSource;
    if (featureSource != null) result.featureSource = featureSource;
    if (causalChain != null) result.causalChain.addAll(causalChain);
    return result;
  }

  InspectBrainElementReply._();

  factory InspectBrainElementReply.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory InspectBrainElementReply.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'InspectBrainElementReply',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOS(1, _omitFieldNames ? '' : 'elementId')
    ..aOS(2, _omitFieldNames ? '' : 'title')
    ..aOS(3, _omitFieldNames ? '' : 'kind')
    ..aOS(4, _omitFieldNames ? '' : 'stateJson')
    ..aOS(5, _omitFieldNames ? '' : 'payloadJson')
    ..aOS(6, _omitFieldNames ? '' : 'csharpSource')
    ..aOS(7, _omitFieldNames ? '' : 'featureSource')
    ..pPM<CausalHopProto>(8, _omitFieldNames ? '' : 'causalChain',
        subBuilder: CausalHopProto.create)
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  InspectBrainElementReply clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  InspectBrainElementReply copyWith(
          void Function(InspectBrainElementReply) updates) =>
      super.copyWith((message) => updates(message as InspectBrainElementReply))
          as InspectBrainElementReply;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static InspectBrainElementReply create() => InspectBrainElementReply._();
  @$core.override
  InspectBrainElementReply createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static InspectBrainElementReply getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<InspectBrainElementReply>(create);
  static InspectBrainElementReply? _defaultInstance;

  @$pb.TagNumber(1)
  $core.String get elementId => $_getSZ(0);
  @$pb.TagNumber(1)
  set elementId($core.String value) => $_setString(0, value);
  @$pb.TagNumber(1)
  $core.bool hasElementId() => $_has(0);
  @$pb.TagNumber(1)
  void clearElementId() => $_clearField(1);

  @$pb.TagNumber(2)
  $core.String get title => $_getSZ(1);
  @$pb.TagNumber(2)
  set title($core.String value) => $_setString(1, value);
  @$pb.TagNumber(2)
  $core.bool hasTitle() => $_has(1);
  @$pb.TagNumber(2)
  void clearTitle() => $_clearField(2);

  @$pb.TagNumber(3)
  $core.String get kind => $_getSZ(2);
  @$pb.TagNumber(3)
  set kind($core.String value) => $_setString(2, value);
  @$pb.TagNumber(3)
  $core.bool hasKind() => $_has(2);
  @$pb.TagNumber(3)
  void clearKind() => $_clearField(3);

  @$pb.TagNumber(4)
  $core.String get stateJson => $_getSZ(3);
  @$pb.TagNumber(4)
  set stateJson($core.String value) => $_setString(3, value);
  @$pb.TagNumber(4)
  $core.bool hasStateJson() => $_has(3);
  @$pb.TagNumber(4)
  void clearStateJson() => $_clearField(4);

  @$pb.TagNumber(5)
  $core.String get payloadJson => $_getSZ(4);
  @$pb.TagNumber(5)
  set payloadJson($core.String value) => $_setString(4, value);
  @$pb.TagNumber(5)
  $core.bool hasPayloadJson() => $_has(4);
  @$pb.TagNumber(5)
  void clearPayloadJson() => $_clearField(5);

  @$pb.TagNumber(6)
  $core.String get csharpSource => $_getSZ(5);
  @$pb.TagNumber(6)
  set csharpSource($core.String value) => $_setString(5, value);
  @$pb.TagNumber(6)
  $core.bool hasCsharpSource() => $_has(5);
  @$pb.TagNumber(6)
  void clearCsharpSource() => $_clearField(6);

  @$pb.TagNumber(7)
  $core.String get featureSource => $_getSZ(6);
  @$pb.TagNumber(7)
  set featureSource($core.String value) => $_setString(6, value);
  @$pb.TagNumber(7)
  $core.bool hasFeatureSource() => $_has(6);
  @$pb.TagNumber(7)
  void clearFeatureSource() => $_clearField(7);

  @$pb.TagNumber(8)
  $pb.PbList<CausalHopProto> get causalChain => $_getList(7);
}

class BrainScopeRequest extends $pb.GeneratedMessage {
  factory BrainScopeRequest({
    $core.String? brainId,
  }) {
    final result = create();
    if (brainId != null) result.brainId = brainId;
    return result;
  }

  BrainScopeRequest._();

  factory BrainScopeRequest.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory BrainScopeRequest.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'BrainScopeRequest',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOS(1, _omitFieldNames ? '' : 'brainId')
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  BrainScopeRequest clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  BrainScopeRequest copyWith(void Function(BrainScopeRequest) updates) =>
      super.copyWith((message) => updates(message as BrainScopeRequest))
          as BrainScopeRequest;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static BrainScopeRequest create() => BrainScopeRequest._();
  @$core.override
  BrainScopeRequest createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static BrainScopeRequest getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<BrainScopeRequest>(create);
  static BrainScopeRequest? _defaultInstance;

  @$pb.TagNumber(1)
  $core.String get brainId => $_getSZ(0);
  @$pb.TagNumber(1)
  set brainId($core.String value) => $_setString(0, value);
  @$pb.TagNumber(1)
  $core.bool hasBrainId() => $_has(0);
  @$pb.TagNumber(1)
  void clearBrainId() => $_clearField(1);
}

class SynapseProto extends $pb.GeneratedMessage {
  factory SynapseProto({
    $core.String? id,
    $core.String? sourceType,
    $core.String? sourceKey,
    $core.String? targetType,
    $core.String? targetKey,
    $core.double? baseWeight,
    $core.double? personalDelta,
    $core.bool? isPlastic,
    $core.String? signalType,
    $core.String? knowledgeId,
  }) {
    final result = create();
    if (id != null) result.id = id;
    if (sourceType != null) result.sourceType = sourceType;
    if (sourceKey != null) result.sourceKey = sourceKey;
    if (targetType != null) result.targetType = targetType;
    if (targetKey != null) result.targetKey = targetKey;
    if (baseWeight != null) result.baseWeight = baseWeight;
    if (personalDelta != null) result.personalDelta = personalDelta;
    if (isPlastic != null) result.isPlastic = isPlastic;
    if (signalType != null) result.signalType = signalType;
    if (knowledgeId != null) result.knowledgeId = knowledgeId;
    return result;
  }

  SynapseProto._();

  factory SynapseProto.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory SynapseProto.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'SynapseProto',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOS(1, _omitFieldNames ? '' : 'id')
    ..aOS(2, _omitFieldNames ? '' : 'sourceType')
    ..aOS(3, _omitFieldNames ? '' : 'sourceKey')
    ..aOS(4, _omitFieldNames ? '' : 'targetType')
    ..aOS(5, _omitFieldNames ? '' : 'targetKey')
    ..aD(6, _omitFieldNames ? '' : 'baseWeight', fieldType: $pb.PbFieldType.OF)
    ..aD(7, _omitFieldNames ? '' : 'personalDelta',
        fieldType: $pb.PbFieldType.OF)
    ..aOB(8, _omitFieldNames ? '' : 'isPlastic')
    ..aOS(9, _omitFieldNames ? '' : 'signalType')
    ..aOS(10, _omitFieldNames ? '' : 'knowledgeId')
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  SynapseProto clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  SynapseProto copyWith(void Function(SynapseProto) updates) =>
      super.copyWith((message) => updates(message as SynapseProto))
          as SynapseProto;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static SynapseProto create() => SynapseProto._();
  @$core.override
  SynapseProto createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static SynapseProto getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<SynapseProto>(create);
  static SynapseProto? _defaultInstance;

  @$pb.TagNumber(1)
  $core.String get id => $_getSZ(0);
  @$pb.TagNumber(1)
  set id($core.String value) => $_setString(0, value);
  @$pb.TagNumber(1)
  $core.bool hasId() => $_has(0);
  @$pb.TagNumber(1)
  void clearId() => $_clearField(1);

  @$pb.TagNumber(2)
  $core.String get sourceType => $_getSZ(1);
  @$pb.TagNumber(2)
  set sourceType($core.String value) => $_setString(1, value);
  @$pb.TagNumber(2)
  $core.bool hasSourceType() => $_has(1);
  @$pb.TagNumber(2)
  void clearSourceType() => $_clearField(2);

  @$pb.TagNumber(3)
  $core.String get sourceKey => $_getSZ(2);
  @$pb.TagNumber(3)
  set sourceKey($core.String value) => $_setString(2, value);
  @$pb.TagNumber(3)
  $core.bool hasSourceKey() => $_has(2);
  @$pb.TagNumber(3)
  void clearSourceKey() => $_clearField(3);

  @$pb.TagNumber(4)
  $core.String get targetType => $_getSZ(3);
  @$pb.TagNumber(4)
  set targetType($core.String value) => $_setString(3, value);
  @$pb.TagNumber(4)
  $core.bool hasTargetType() => $_has(3);
  @$pb.TagNumber(4)
  void clearTargetType() => $_clearField(4);

  @$pb.TagNumber(5)
  $core.String get targetKey => $_getSZ(4);
  @$pb.TagNumber(5)
  set targetKey($core.String value) => $_setString(4, value);
  @$pb.TagNumber(5)
  $core.bool hasTargetKey() => $_has(4);
  @$pb.TagNumber(5)
  void clearTargetKey() => $_clearField(5);

  @$pb.TagNumber(6)
  $core.double get baseWeight => $_getN(5);
  @$pb.TagNumber(6)
  set baseWeight($core.double value) => $_setFloat(5, value);
  @$pb.TagNumber(6)
  $core.bool hasBaseWeight() => $_has(5);
  @$pb.TagNumber(6)
  void clearBaseWeight() => $_clearField(6);

  @$pb.TagNumber(7)
  $core.double get personalDelta => $_getN(6);
  @$pb.TagNumber(7)
  set personalDelta($core.double value) => $_setFloat(6, value);
  @$pb.TagNumber(7)
  $core.bool hasPersonalDelta() => $_has(6);
  @$pb.TagNumber(7)
  void clearPersonalDelta() => $_clearField(7);

  @$pb.TagNumber(8)
  $core.bool get isPlastic => $_getBF(7);
  @$pb.TagNumber(8)
  set isPlastic($core.bool value) => $_setBool(7, value);
  @$pb.TagNumber(8)
  $core.bool hasIsPlastic() => $_has(7);
  @$pb.TagNumber(8)
  void clearIsPlastic() => $_clearField(8);

  @$pb.TagNumber(9)
  $core.String get signalType => $_getSZ(8);
  @$pb.TagNumber(9)
  set signalType($core.String value) => $_setString(8, value);
  @$pb.TagNumber(9)
  $core.bool hasSignalType() => $_has(8);
  @$pb.TagNumber(9)
  void clearSignalType() => $_clearField(9);

  @$pb.TagNumber(10)
  $core.String get knowledgeId => $_getSZ(9);
  @$pb.TagNumber(10)
  set knowledgeId($core.String value) => $_setString(9, value);
  @$pb.TagNumber(10)
  $core.bool hasKnowledgeId() => $_has(9);
  @$pb.TagNumber(10)
  void clearKnowledgeId() => $_clearField(10);
}

class SynapsesReply extends $pb.GeneratedMessage {
  factory SynapsesReply({
    $core.Iterable<SynapseProto>? synapses,
  }) {
    final result = create();
    if (synapses != null) result.synapses.addAll(synapses);
    return result;
  }

  SynapsesReply._();

  factory SynapsesReply.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory SynapsesReply.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'SynapsesReply',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..pPM<SynapseProto>(1, _omitFieldNames ? '' : 'synapses',
        subBuilder: SynapseProto.create)
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  SynapsesReply clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  SynapsesReply copyWith(void Function(SynapsesReply) updates) =>
      super.copyWith((message) => updates(message as SynapsesReply))
          as SynapsesReply;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static SynapsesReply create() => SynapsesReply._();
  @$core.override
  SynapsesReply createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static SynapsesReply getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<SynapsesReply>(create);
  static SynapsesReply? _defaultInstance;

  @$pb.TagNumber(1)
  $pb.PbList<SynapseProto> get synapses => $_getList(0);
}

class ConnectSynapseRequest extends $pb.GeneratedMessage {
  factory ConnectSynapseRequest({
    $core.String? brainId,
    SynapseProto? synapse,
  }) {
    final result = create();
    if (brainId != null) result.brainId = brainId;
    if (synapse != null) result.synapse = synapse;
    return result;
  }

  ConnectSynapseRequest._();

  factory ConnectSynapseRequest.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory ConnectSynapseRequest.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'ConnectSynapseRequest',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOS(1, _omitFieldNames ? '' : 'brainId')
    ..aOM<SynapseProto>(2, _omitFieldNames ? '' : 'synapse',
        subBuilder: SynapseProto.create)
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  ConnectSynapseRequest clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  ConnectSynapseRequest copyWith(
          void Function(ConnectSynapseRequest) updates) =>
      super.copyWith((message) => updates(message as ConnectSynapseRequest))
          as ConnectSynapseRequest;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static ConnectSynapseRequest create() => ConnectSynapseRequest._();
  @$core.override
  ConnectSynapseRequest createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static ConnectSynapseRequest getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<ConnectSynapseRequest>(create);
  static ConnectSynapseRequest? _defaultInstance;

  @$pb.TagNumber(1)
  $core.String get brainId => $_getSZ(0);
  @$pb.TagNumber(1)
  set brainId($core.String value) => $_setString(0, value);
  @$pb.TagNumber(1)
  $core.bool hasBrainId() => $_has(0);
  @$pb.TagNumber(1)
  void clearBrainId() => $_clearField(1);

  @$pb.TagNumber(2)
  SynapseProto get synapse => $_getN(1);
  @$pb.TagNumber(2)
  set synapse(SynapseProto value) => $_setField(2, value);
  @$pb.TagNumber(2)
  $core.bool hasSynapse() => $_has(1);
  @$pb.TagNumber(2)
  void clearSynapse() => $_clearField(2);
  @$pb.TagNumber(2)
  SynapseProto ensureSynapse() => $_ensure(1);
}

class DisconnectSynapseRequest extends $pb.GeneratedMessage {
  factory DisconnectSynapseRequest({
    $core.String? brainId,
    $core.String? synapseId,
  }) {
    final result = create();
    if (brainId != null) result.brainId = brainId;
    if (synapseId != null) result.synapseId = synapseId;
    return result;
  }

  DisconnectSynapseRequest._();

  factory DisconnectSynapseRequest.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory DisconnectSynapseRequest.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'DisconnectSynapseRequest',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOS(1, _omitFieldNames ? '' : 'brainId')
    ..aOS(2, _omitFieldNames ? '' : 'synapseId')
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  DisconnectSynapseRequest clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  DisconnectSynapseRequest copyWith(
          void Function(DisconnectSynapseRequest) updates) =>
      super.copyWith((message) => updates(message as DisconnectSynapseRequest))
          as DisconnectSynapseRequest;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static DisconnectSynapseRequest create() => DisconnectSynapseRequest._();
  @$core.override
  DisconnectSynapseRequest createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static DisconnectSynapseRequest getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<DisconnectSynapseRequest>(create);
  static DisconnectSynapseRequest? _defaultInstance;

  @$pb.TagNumber(1)
  $core.String get brainId => $_getSZ(0);
  @$pb.TagNumber(1)
  set brainId($core.String value) => $_setString(0, value);
  @$pb.TagNumber(1)
  $core.bool hasBrainId() => $_has(0);
  @$pb.TagNumber(1)
  void clearBrainId() => $_clearField(1);

  @$pb.TagNumber(2)
  $core.String get synapseId => $_getSZ(1);
  @$pb.TagNumber(2)
  set synapseId($core.String value) => $_setString(1, value);
  @$pb.TagNumber(2)
  $core.bool hasSynapseId() => $_has(1);
  @$pb.TagNumber(2)
  void clearSynapseId() => $_clearField(2);
}

class DisconnectSynapseReply extends $pb.GeneratedMessage {
  factory DisconnectSynapseReply({
    $core.bool? disconnected,
  }) {
    final result = create();
    if (disconnected != null) result.disconnected = disconnected;
    return result;
  }

  DisconnectSynapseReply._();

  factory DisconnectSynapseReply.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory DisconnectSynapseReply.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'DisconnectSynapseReply',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOB(1, _omitFieldNames ? '' : 'disconnected')
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  DisconnectSynapseReply clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  DisconnectSynapseReply copyWith(
          void Function(DisconnectSynapseReply) updates) =>
      super.copyWith((message) => updates(message as DisconnectSynapseReply))
          as DisconnectSynapseReply;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static DisconnectSynapseReply create() => DisconnectSynapseReply._();
  @$core.override
  DisconnectSynapseReply createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static DisconnectSynapseReply getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<DisconnectSynapseReply>(create);
  static DisconnectSynapseReply? _defaultInstance;

  @$pb.TagNumber(1)
  $core.bool get disconnected => $_getBF(0);
  @$pb.TagNumber(1)
  set disconnected($core.bool value) => $_setBool(0, value);
  @$pb.TagNumber(1)
  $core.bool hasDisconnected() => $_has(0);
  @$pb.TagNumber(1)
  void clearDisconnected() => $_clearField(1);
}

class SendSignalRequest extends $pb.GeneratedMessage {
  factory SendSignalRequest({
    $core.String? brainId,
    $core.String? signalName,
    $core.String? payloadJson,
  }) {
    final result = create();
    if (brainId != null) result.brainId = brainId;
    if (signalName != null) result.signalName = signalName;
    if (payloadJson != null) result.payloadJson = payloadJson;
    return result;
  }

  SendSignalRequest._();

  factory SendSignalRequest.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory SendSignalRequest.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'SendSignalRequest',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOS(1, _omitFieldNames ? '' : 'brainId')
    ..aOS(2, _omitFieldNames ? '' : 'signalName')
    ..aOS(3, _omitFieldNames ? '' : 'payloadJson')
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  SendSignalRequest clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  SendSignalRequest copyWith(void Function(SendSignalRequest) updates) =>
      super.copyWith((message) => updates(message as SendSignalRequest))
          as SendSignalRequest;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static SendSignalRequest create() => SendSignalRequest._();
  @$core.override
  SendSignalRequest createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static SendSignalRequest getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<SendSignalRequest>(create);
  static SendSignalRequest? _defaultInstance;

  @$pb.TagNumber(1)
  $core.String get brainId => $_getSZ(0);
  @$pb.TagNumber(1)
  set brainId($core.String value) => $_setString(0, value);
  @$pb.TagNumber(1)
  $core.bool hasBrainId() => $_has(0);
  @$pb.TagNumber(1)
  void clearBrainId() => $_clearField(1);

  @$pb.TagNumber(2)
  $core.String get signalName => $_getSZ(1);
  @$pb.TagNumber(2)
  set signalName($core.String value) => $_setString(1, value);
  @$pb.TagNumber(2)
  $core.bool hasSignalName() => $_has(1);
  @$pb.TagNumber(2)
  void clearSignalName() => $_clearField(2);

  @$pb.TagNumber(3)
  $core.String get payloadJson => $_getSZ(2);
  @$pb.TagNumber(3)
  set payloadJson($core.String value) => $_setString(2, value);
  @$pb.TagNumber(3)
  $core.bool hasPayloadJson() => $_has(2);
  @$pb.TagNumber(3)
  void clearPayloadJson() => $_clearField(3);
}

class SendSignalReply extends $pb.GeneratedMessage {
  factory SendSignalReply({
    $core.String? causeId,
  }) {
    final result = create();
    if (causeId != null) result.causeId = causeId;
    return result;
  }

  SendSignalReply._();

  factory SendSignalReply.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory SendSignalReply.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'SendSignalReply',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOS(1, _omitFieldNames ? '' : 'causeId')
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  SendSignalReply clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  SendSignalReply copyWith(void Function(SendSignalReply) updates) =>
      super.copyWith((message) => updates(message as SendSignalReply))
          as SendSignalReply;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static SendSignalReply create() => SendSignalReply._();
  @$core.override
  SendSignalReply createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static SendSignalReply getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<SendSignalReply>(create);
  static SendSignalReply? _defaultInstance;

  @$pb.TagNumber(1)
  $core.String get causeId => $_getSZ(0);
  @$pb.TagNumber(1)
  set causeId($core.String value) => $_setString(0, value);
  @$pb.TagNumber(1)
  $core.bool hasCauseId() => $_has(0);
  @$pb.TagNumber(1)
  void clearCauseId() => $_clearField(1);
}

class AskSignalRequest extends $pb.GeneratedMessage {
  factory AskSignalRequest({
    $core.String? brainId,
    $core.String? requestSignalName,
    $core.String? requestPayloadJson,
    $core.String? expectedReplySignalName,
  }) {
    final result = create();
    if (brainId != null) result.brainId = brainId;
    if (requestSignalName != null) result.requestSignalName = requestSignalName;
    if (requestPayloadJson != null)
      result.requestPayloadJson = requestPayloadJson;
    if (expectedReplySignalName != null)
      result.expectedReplySignalName = expectedReplySignalName;
    return result;
  }

  AskSignalRequest._();

  factory AskSignalRequest.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory AskSignalRequest.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'AskSignalRequest',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOS(1, _omitFieldNames ? '' : 'brainId')
    ..aOS(2, _omitFieldNames ? '' : 'requestSignalName')
    ..aOS(3, _omitFieldNames ? '' : 'requestPayloadJson')
    ..aOS(4, _omitFieldNames ? '' : 'expectedReplySignalName')
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  AskSignalRequest clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  AskSignalRequest copyWith(void Function(AskSignalRequest) updates) =>
      super.copyWith((message) => updates(message as AskSignalRequest))
          as AskSignalRequest;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static AskSignalRequest create() => AskSignalRequest._();
  @$core.override
  AskSignalRequest createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static AskSignalRequest getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<AskSignalRequest>(create);
  static AskSignalRequest? _defaultInstance;

  @$pb.TagNumber(1)
  $core.String get brainId => $_getSZ(0);
  @$pb.TagNumber(1)
  set brainId($core.String value) => $_setString(0, value);
  @$pb.TagNumber(1)
  $core.bool hasBrainId() => $_has(0);
  @$pb.TagNumber(1)
  void clearBrainId() => $_clearField(1);

  @$pb.TagNumber(2)
  $core.String get requestSignalName => $_getSZ(1);
  @$pb.TagNumber(2)
  set requestSignalName($core.String value) => $_setString(1, value);
  @$pb.TagNumber(2)
  $core.bool hasRequestSignalName() => $_has(1);
  @$pb.TagNumber(2)
  void clearRequestSignalName() => $_clearField(2);

  @$pb.TagNumber(3)
  $core.String get requestPayloadJson => $_getSZ(2);
  @$pb.TagNumber(3)
  set requestPayloadJson($core.String value) => $_setString(2, value);
  @$pb.TagNumber(3)
  $core.bool hasRequestPayloadJson() => $_has(2);
  @$pb.TagNumber(3)
  void clearRequestPayloadJson() => $_clearField(3);

  @$pb.TagNumber(4)
  $core.String get expectedReplySignalName => $_getSZ(3);
  @$pb.TagNumber(4)
  set expectedReplySignalName($core.String value) => $_setString(3, value);
  @$pb.TagNumber(4)
  $core.bool hasExpectedReplySignalName() => $_has(3);
  @$pb.TagNumber(4)
  void clearExpectedReplySignalName() => $_clearField(4);
}

class BrainImpulseProto extends $pb.GeneratedMessage {
  factory BrainImpulseProto({
    $core.String? causeId,
    $core.String? sourceNeuronId,
    $core.String? signalName,
    $core.String? payloadJson,
  }) {
    final result = create();
    if (causeId != null) result.causeId = causeId;
    if (sourceNeuronId != null) result.sourceNeuronId = sourceNeuronId;
    if (signalName != null) result.signalName = signalName;
    if (payloadJson != null) result.payloadJson = payloadJson;
    return result;
  }

  BrainImpulseProto._();

  factory BrainImpulseProto.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory BrainImpulseProto.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'BrainImpulseProto',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOS(1, _omitFieldNames ? '' : 'causeId')
    ..aOS(2, _omitFieldNames ? '' : 'sourceNeuronId')
    ..aOS(3, _omitFieldNames ? '' : 'signalName')
    ..aOS(4, _omitFieldNames ? '' : 'payloadJson')
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  BrainImpulseProto clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  BrainImpulseProto copyWith(void Function(BrainImpulseProto) updates) =>
      super.copyWith((message) => updates(message as BrainImpulseProto))
          as BrainImpulseProto;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static BrainImpulseProto create() => BrainImpulseProto._();
  @$core.override
  BrainImpulseProto createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static BrainImpulseProto getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<BrainImpulseProto>(create);
  static BrainImpulseProto? _defaultInstance;

  @$pb.TagNumber(1)
  $core.String get causeId => $_getSZ(0);
  @$pb.TagNumber(1)
  set causeId($core.String value) => $_setString(0, value);
  @$pb.TagNumber(1)
  $core.bool hasCauseId() => $_has(0);
  @$pb.TagNumber(1)
  void clearCauseId() => $_clearField(1);

  @$pb.TagNumber(2)
  $core.String get sourceNeuronId => $_getSZ(1);
  @$pb.TagNumber(2)
  set sourceNeuronId($core.String value) => $_setString(1, value);
  @$pb.TagNumber(2)
  $core.bool hasSourceNeuronId() => $_has(1);
  @$pb.TagNumber(2)
  void clearSourceNeuronId() => $_clearField(2);

  @$pb.TagNumber(3)
  $core.String get signalName => $_getSZ(2);
  @$pb.TagNumber(3)
  set signalName($core.String value) => $_setString(2, value);
  @$pb.TagNumber(3)
  $core.bool hasSignalName() => $_has(2);
  @$pb.TagNumber(3)
  void clearSignalName() => $_clearField(3);

  @$pb.TagNumber(4)
  $core.String get payloadJson => $_getSZ(3);
  @$pb.TagNumber(4)
  set payloadJson($core.String value) => $_setString(3, value);
  @$pb.TagNumber(4)
  $core.bool hasPayloadJson() => $_has(3);
  @$pb.TagNumber(4)
  void clearPayloadJson() => $_clearField(4);
}

class LearnOutcomeRequest extends $pb.GeneratedMessage {
  factory LearnOutcomeRequest({
    $core.String? brainId,
    $core.String? causeId,
    $core.double? valence,
  }) {
    final result = create();
    if (brainId != null) result.brainId = brainId;
    if (causeId != null) result.causeId = causeId;
    if (valence != null) result.valence = valence;
    return result;
  }

  LearnOutcomeRequest._();

  factory LearnOutcomeRequest.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory LearnOutcomeRequest.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'LearnOutcomeRequest',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOS(1, _omitFieldNames ? '' : 'brainId')
    ..aOS(2, _omitFieldNames ? '' : 'causeId')
    ..aD(3, _omitFieldNames ? '' : 'valence', fieldType: $pb.PbFieldType.OF)
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  LearnOutcomeRequest clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  LearnOutcomeRequest copyWith(void Function(LearnOutcomeRequest) updates) =>
      super.copyWith((message) => updates(message as LearnOutcomeRequest))
          as LearnOutcomeRequest;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static LearnOutcomeRequest create() => LearnOutcomeRequest._();
  @$core.override
  LearnOutcomeRequest createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static LearnOutcomeRequest getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<LearnOutcomeRequest>(create);
  static LearnOutcomeRequest? _defaultInstance;

  @$pb.TagNumber(1)
  $core.String get brainId => $_getSZ(0);
  @$pb.TagNumber(1)
  set brainId($core.String value) => $_setString(0, value);
  @$pb.TagNumber(1)
  $core.bool hasBrainId() => $_has(0);
  @$pb.TagNumber(1)
  void clearBrainId() => $_clearField(1);

  @$pb.TagNumber(2)
  $core.String get causeId => $_getSZ(1);
  @$pb.TagNumber(2)
  set causeId($core.String value) => $_setString(1, value);
  @$pb.TagNumber(2)
  $core.bool hasCauseId() => $_has(1);
  @$pb.TagNumber(2)
  void clearCauseId() => $_clearField(2);

  @$pb.TagNumber(3)
  $core.double get valence => $_getN(2);
  @$pb.TagNumber(3)
  set valence($core.double value) => $_setFloat(2, value);
  @$pb.TagNumber(3)
  $core.bool hasValence() => $_has(2);
  @$pb.TagNumber(3)
  void clearValence() => $_clearField(3);
}

class LearnOutcomeReply extends $pb.GeneratedMessage {
  factory LearnOutcomeReply({
    $core.bool? learned,
  }) {
    final result = create();
    if (learned != null) result.learned = learned;
    return result;
  }

  LearnOutcomeReply._();

  factory LearnOutcomeReply.fromBuffer($core.List<$core.int> data,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromBuffer(data, registry);
  factory LearnOutcomeReply.fromJson($core.String json,
          [$pb.ExtensionRegistry registry = $pb.ExtensionRegistry.EMPTY]) =>
      create()..mergeFromJson(json, registry);

  static final $pb.BuilderInfo _i = $pb.BuilderInfo(
      _omitMessageNames ? '' : 'LearnOutcomeReply',
      package: const $pb.PackageName(_omitMessageNames ? '' : 'intochat.os'),
      createEmptyInstance: create)
    ..aOB(1, _omitFieldNames ? '' : 'learned')
    ..hasRequiredFields = false;

  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  LearnOutcomeReply clone() => deepCopy();
  @$core.Deprecated('See https://github.com/google/protobuf.dart/issues/998.')
  LearnOutcomeReply copyWith(void Function(LearnOutcomeReply) updates) =>
      super.copyWith((message) => updates(message as LearnOutcomeReply))
          as LearnOutcomeReply;

  @$core.override
  $pb.BuilderInfo get info_ => _i;

  @$core.pragma('dart2js:noInline')
  static LearnOutcomeReply create() => LearnOutcomeReply._();
  @$core.override
  LearnOutcomeReply createEmptyInstance() => create();
  @$core.pragma('dart2js:noInline')
  static LearnOutcomeReply getDefault() => _defaultInstance ??=
      $pb.GeneratedMessage.$_defaultFor<LearnOutcomeReply>(create);
  static LearnOutcomeReply? _defaultInstance;

  @$pb.TagNumber(1)
  $core.bool get learned => $_getBF(0);
  @$pb.TagNumber(1)
  set learned($core.bool value) => $_setBool(0, value);
  @$pb.TagNumber(1)
  $core.bool hasLearned() => $_has(0);
  @$pb.TagNumber(1)
  void clearLearned() => $_clearField(1);
}

const $core.bool _omitFieldNames =
    $core.bool.fromEnvironment('protobuf.omit_field_names');
const $core.bool _omitMessageNames =
    $core.bool.fromEnvironment('protobuf.omit_message_names');
