// This is a generated file - do not edit.
//
// Generated from neurons.proto.

// @dart = 3.3

// ignore_for_file: annotate_overrides, camel_case_types, comment_references
// ignore_for_file: constant_identifier_names
// ignore_for_file: curly_braces_in_flow_control_structures
// ignore_for_file: deprecated_member_use_from_same_package, library_prefixes
// ignore_for_file: non_constant_identifier_names, prefer_relative_imports

import 'dart:async' as $async;
import 'dart:core' as $core;

import 'package:grpc/service_api.dart' as $grpc;
import 'package:protobuf/protobuf.dart' as $pb;

import 'neurons.pb.dart' as $0;

export 'neurons.pb.dart';

/// The operations the OS has: call a neuron contract, watch a source's signals, read a neuron's inspectable state.
/// Payloads are JSON with the HTTP surface's web defaults; the C# contracts are the schema.
@$pb.GrpcServiceName('intochat.os.Neurons')
class NeuronsClient extends $grpc.Client {
  /// The hostname for this service.
  static const $core.String defaultHost = '';

  /// OAuth scopes needed for the client.
  static const $core.List<$core.String> oauthScopes = [
    '',
  ];

  NeuronsClient(super.channel, {super.options, super.interceptors});

  $grpc.ResponseFuture<$0.CallReply> call(
    $0.CallRequest request, {
    $grpc.CallOptions? options,
  }) {
    return $createUnaryCall(_$call, request, options: options);
  }

  $grpc.ResponseStream<$0.SignalEnvelope> watch(
    $0.WatchRequest request, {
    $grpc.CallOptions? options,
  }) {
    return $createStreamingCall(_$watch, $async.Stream.fromIterable([request]),
        options: options);
  }

  $grpc.ResponseFuture<$0.NeuronStateReply> readState(
    $0.NeuronStateRequest request, {
    $grpc.CallOptions? options,
  }) {
    return $createUnaryCall(_$readState, request, options: options);
  }

  /// A named script's signals, brain-wide by type, from the position the brain keeps for it (IScriptCursor); nothing dropped.
  $grpc.ResponseStream<$0.SignalEnvelope> follow(
    $0.FollowRequest request, {
    $grpc.CallOptions? options,
  }) {
    return $createStreamingCall(_$follow, $async.Stream.fromIterable([request]),
        options: options);
  }

  /// Streams the 3-tier brain topology snapshot, incremental topology deltas, and 60Hz micro-batched signal flights.
  $grpc.ResponseStream<$0.BrainActivityFrameProto> streamBrainActivity(
    $0.StreamBrainActivityRequest request, {
    $grpc.CallOptions? options,
  }) {
    return $createStreamingCall(
        _$streamBrainActivity, $async.Stream.fromIterable([request]),
        options: options);
  }

  /// Inspects a single brain node, edge, behavior script, memory item, or trace causal chain with vault secret redaction.
  $grpc.ResponseFuture<$0.InspectBrainElementReply> inspectBrainElement(
    $0.InspectBrainElementRequest request, {
    $grpc.CallOptions? options,
  }) {
    return $createUnaryCall(_$inspectBrainElement, request, options: options);
  }

  $grpc.ResponseFuture<$0.SynapsesReply> getSynapses(
    $0.BrainScopeRequest request, {
    $grpc.CallOptions? options,
  }) {
    return $createUnaryCall(_$getSynapses, request, options: options);
  }

  $grpc.ResponseFuture<$0.SynapseProto> connectSynapse(
    $0.ConnectSynapseRequest request, {
    $grpc.CallOptions? options,
  }) {
    return $createUnaryCall(_$connectSynapse, request, options: options);
  }

  $grpc.ResponseFuture<$0.DisconnectSynapseReply> disconnectSynapse(
    $0.DisconnectSynapseRequest request, {
    $grpc.CallOptions? options,
  }) {
    return $createUnaryCall(_$disconnectSynapse, request, options: options);
  }

  $grpc.ResponseFuture<$0.SendSignalReply> sendSignal(
    $0.SendSignalRequest request, {
    $grpc.CallOptions? options,
  }) {
    return $createUnaryCall(_$sendSignal, request, options: options);
  }

  $grpc.ResponseFuture<$0.BrainImpulseProto> askSignal(
    $0.AskSignalRequest request, {
    $grpc.CallOptions? options,
  }) {
    return $createUnaryCall(_$askSignal, request, options: options);
  }

  $grpc.ResponseStream<$0.BrainImpulseProto> propagateSignal(
    $0.SendSignalRequest request, {
    $grpc.CallOptions? options,
  }) {
    return $createStreamingCall(
        _$propagateSignal, $async.Stream.fromIterable([request]),
        options: options);
  }

  $grpc.ResponseFuture<$0.LearnOutcomeReply> learnOutcome(
    $0.LearnOutcomeRequest request, {
    $grpc.CallOptions? options,
  }) {
    return $createUnaryCall(_$learnOutcome, request, options: options);
  }

  // method descriptors

  static final _$call = $grpc.ClientMethod<$0.CallRequest, $0.CallReply>(
      '/intochat.os.Neurons/Call',
      ($0.CallRequest value) => value.writeToBuffer(),
      $0.CallReply.fromBuffer);
  static final _$watch = $grpc.ClientMethod<$0.WatchRequest, $0.SignalEnvelope>(
      '/intochat.os.Neurons/Watch',
      ($0.WatchRequest value) => value.writeToBuffer(),
      $0.SignalEnvelope.fromBuffer);
  static final _$readState =
      $grpc.ClientMethod<$0.NeuronStateRequest, $0.NeuronStateReply>(
          '/intochat.os.Neurons/ReadState',
          ($0.NeuronStateRequest value) => value.writeToBuffer(),
          $0.NeuronStateReply.fromBuffer);
  static final _$follow =
      $grpc.ClientMethod<$0.FollowRequest, $0.SignalEnvelope>(
          '/intochat.os.Neurons/Follow',
          ($0.FollowRequest value) => value.writeToBuffer(),
          $0.SignalEnvelope.fromBuffer);
  static final _$streamBrainActivity = $grpc.ClientMethod<
          $0.StreamBrainActivityRequest, $0.BrainActivityFrameProto>(
      '/intochat.os.Neurons/StreamBrainActivity',
      ($0.StreamBrainActivityRequest value) => value.writeToBuffer(),
      $0.BrainActivityFrameProto.fromBuffer);
  static final _$inspectBrainElement = $grpc.ClientMethod<
          $0.InspectBrainElementRequest, $0.InspectBrainElementReply>(
      '/intochat.os.Neurons/InspectBrainElement',
      ($0.InspectBrainElementRequest value) => value.writeToBuffer(),
      $0.InspectBrainElementReply.fromBuffer);
  static final _$getSynapses =
      $grpc.ClientMethod<$0.BrainScopeRequest, $0.SynapsesReply>(
          '/intochat.os.Neurons/GetSynapses',
          ($0.BrainScopeRequest value) => value.writeToBuffer(),
          $0.SynapsesReply.fromBuffer);
  static final _$connectSynapse =
      $grpc.ClientMethod<$0.ConnectSynapseRequest, $0.SynapseProto>(
          '/intochat.os.Neurons/ConnectSynapse',
          ($0.ConnectSynapseRequest value) => value.writeToBuffer(),
          $0.SynapseProto.fromBuffer);
  static final _$disconnectSynapse = $grpc.ClientMethod<
          $0.DisconnectSynapseRequest, $0.DisconnectSynapseReply>(
      '/intochat.os.Neurons/DisconnectSynapse',
      ($0.DisconnectSynapseRequest value) => value.writeToBuffer(),
      $0.DisconnectSynapseReply.fromBuffer);
  static final _$sendSignal =
      $grpc.ClientMethod<$0.SendSignalRequest, $0.SendSignalReply>(
          '/intochat.os.Neurons/SendSignal',
          ($0.SendSignalRequest value) => value.writeToBuffer(),
          $0.SendSignalReply.fromBuffer);
  static final _$askSignal =
      $grpc.ClientMethod<$0.AskSignalRequest, $0.BrainImpulseProto>(
          '/intochat.os.Neurons/AskSignal',
          ($0.AskSignalRequest value) => value.writeToBuffer(),
          $0.BrainImpulseProto.fromBuffer);
  static final _$propagateSignal =
      $grpc.ClientMethod<$0.SendSignalRequest, $0.BrainImpulseProto>(
          '/intochat.os.Neurons/PropagateSignal',
          ($0.SendSignalRequest value) => value.writeToBuffer(),
          $0.BrainImpulseProto.fromBuffer);
  static final _$learnOutcome =
      $grpc.ClientMethod<$0.LearnOutcomeRequest, $0.LearnOutcomeReply>(
          '/intochat.os.Neurons/LearnOutcome',
          ($0.LearnOutcomeRequest value) => value.writeToBuffer(),
          $0.LearnOutcomeReply.fromBuffer);
}

@$pb.GrpcServiceName('intochat.os.Neurons')
abstract class NeuronsServiceBase extends $grpc.Service {
  $core.String get $name => 'intochat.os.Neurons';

  NeuronsServiceBase() {
    $addMethod($grpc.ServiceMethod<$0.CallRequest, $0.CallReply>(
        'Call',
        call_Pre,
        false,
        false,
        ($core.List<$core.int> value) => $0.CallRequest.fromBuffer(value),
        ($0.CallReply value) => value.writeToBuffer()));
    $addMethod($grpc.ServiceMethod<$0.WatchRequest, $0.SignalEnvelope>(
        'Watch',
        watch_Pre,
        false,
        true,
        ($core.List<$core.int> value) => $0.WatchRequest.fromBuffer(value),
        ($0.SignalEnvelope value) => value.writeToBuffer()));
    $addMethod($grpc.ServiceMethod<$0.NeuronStateRequest, $0.NeuronStateReply>(
        'ReadState',
        readState_Pre,
        false,
        false,
        ($core.List<$core.int> value) =>
            $0.NeuronStateRequest.fromBuffer(value),
        ($0.NeuronStateReply value) => value.writeToBuffer()));
    $addMethod($grpc.ServiceMethod<$0.FollowRequest, $0.SignalEnvelope>(
        'Follow',
        follow_Pre,
        false,
        true,
        ($core.List<$core.int> value) => $0.FollowRequest.fromBuffer(value),
        ($0.SignalEnvelope value) => value.writeToBuffer()));
    $addMethod($grpc.ServiceMethod<$0.StreamBrainActivityRequest,
            $0.BrainActivityFrameProto>(
        'StreamBrainActivity',
        streamBrainActivity_Pre,
        false,
        true,
        ($core.List<$core.int> value) =>
            $0.StreamBrainActivityRequest.fromBuffer(value),
        ($0.BrainActivityFrameProto value) => value.writeToBuffer()));
    $addMethod($grpc.ServiceMethod<$0.InspectBrainElementRequest,
            $0.InspectBrainElementReply>(
        'InspectBrainElement',
        inspectBrainElement_Pre,
        false,
        false,
        ($core.List<$core.int> value) =>
            $0.InspectBrainElementRequest.fromBuffer(value),
        ($0.InspectBrainElementReply value) => value.writeToBuffer()));
    $addMethod($grpc.ServiceMethod<$0.BrainScopeRequest, $0.SynapsesReply>(
        'GetSynapses',
        getSynapses_Pre,
        false,
        false,
        ($core.List<$core.int> value) => $0.BrainScopeRequest.fromBuffer(value),
        ($0.SynapsesReply value) => value.writeToBuffer()));
    $addMethod($grpc.ServiceMethod<$0.ConnectSynapseRequest, $0.SynapseProto>(
        'ConnectSynapse',
        connectSynapse_Pre,
        false,
        false,
        ($core.List<$core.int> value) =>
            $0.ConnectSynapseRequest.fromBuffer(value),
        ($0.SynapseProto value) => value.writeToBuffer()));
    $addMethod($grpc.ServiceMethod<$0.DisconnectSynapseRequest,
            $0.DisconnectSynapseReply>(
        'DisconnectSynapse',
        disconnectSynapse_Pre,
        false,
        false,
        ($core.List<$core.int> value) =>
            $0.DisconnectSynapseRequest.fromBuffer(value),
        ($0.DisconnectSynapseReply value) => value.writeToBuffer()));
    $addMethod($grpc.ServiceMethod<$0.SendSignalRequest, $0.SendSignalReply>(
        'SendSignal',
        sendSignal_Pre,
        false,
        false,
        ($core.List<$core.int> value) => $0.SendSignalRequest.fromBuffer(value),
        ($0.SendSignalReply value) => value.writeToBuffer()));
    $addMethod($grpc.ServiceMethod<$0.AskSignalRequest, $0.BrainImpulseProto>(
        'AskSignal',
        askSignal_Pre,
        false,
        false,
        ($core.List<$core.int> value) => $0.AskSignalRequest.fromBuffer(value),
        ($0.BrainImpulseProto value) => value.writeToBuffer()));
    $addMethod($grpc.ServiceMethod<$0.SendSignalRequest, $0.BrainImpulseProto>(
        'PropagateSignal',
        propagateSignal_Pre,
        false,
        true,
        ($core.List<$core.int> value) => $0.SendSignalRequest.fromBuffer(value),
        ($0.BrainImpulseProto value) => value.writeToBuffer()));
    $addMethod(
        $grpc.ServiceMethod<$0.LearnOutcomeRequest, $0.LearnOutcomeReply>(
            'LearnOutcome',
            learnOutcome_Pre,
            false,
            false,
            ($core.List<$core.int> value) =>
                $0.LearnOutcomeRequest.fromBuffer(value),
            ($0.LearnOutcomeReply value) => value.writeToBuffer()));
  }

  $async.Future<$0.CallReply> call_Pre(
      $grpc.ServiceCall $call, $async.Future<$0.CallRequest> $request) async {
    return call($call, await $request);
  }

  $async.Future<$0.CallReply> call(
      $grpc.ServiceCall call, $0.CallRequest request);

  $async.Stream<$0.SignalEnvelope> watch_Pre(
      $grpc.ServiceCall $call, $async.Future<$0.WatchRequest> $request) async* {
    yield* watch($call, await $request);
  }

  $async.Stream<$0.SignalEnvelope> watch(
      $grpc.ServiceCall call, $0.WatchRequest request);

  $async.Future<$0.NeuronStateReply> readState_Pre($grpc.ServiceCall $call,
      $async.Future<$0.NeuronStateRequest> $request) async {
    return readState($call, await $request);
  }

  $async.Future<$0.NeuronStateReply> readState(
      $grpc.ServiceCall call, $0.NeuronStateRequest request);

  $async.Stream<$0.SignalEnvelope> follow_Pre($grpc.ServiceCall $call,
      $async.Future<$0.FollowRequest> $request) async* {
    yield* follow($call, await $request);
  }

  $async.Stream<$0.SignalEnvelope> follow(
      $grpc.ServiceCall call, $0.FollowRequest request);

  $async.Stream<$0.BrainActivityFrameProto> streamBrainActivity_Pre(
      $grpc.ServiceCall $call,
      $async.Future<$0.StreamBrainActivityRequest> $request) async* {
    yield* streamBrainActivity($call, await $request);
  }

  $async.Stream<$0.BrainActivityFrameProto> streamBrainActivity(
      $grpc.ServiceCall call, $0.StreamBrainActivityRequest request);

  $async.Future<$0.InspectBrainElementReply> inspectBrainElement_Pre(
      $grpc.ServiceCall $call,
      $async.Future<$0.InspectBrainElementRequest> $request) async {
    return inspectBrainElement($call, await $request);
  }

  $async.Future<$0.InspectBrainElementReply> inspectBrainElement(
      $grpc.ServiceCall call, $0.InspectBrainElementRequest request);

  $async.Future<$0.SynapsesReply> getSynapses_Pre($grpc.ServiceCall $call,
      $async.Future<$0.BrainScopeRequest> $request) async {
    return getSynapses($call, await $request);
  }

  $async.Future<$0.SynapsesReply> getSynapses(
      $grpc.ServiceCall call, $0.BrainScopeRequest request);

  $async.Future<$0.SynapseProto> connectSynapse_Pre($grpc.ServiceCall $call,
      $async.Future<$0.ConnectSynapseRequest> $request) async {
    return connectSynapse($call, await $request);
  }

  $async.Future<$0.SynapseProto> connectSynapse(
      $grpc.ServiceCall call, $0.ConnectSynapseRequest request);

  $async.Future<$0.DisconnectSynapseReply> disconnectSynapse_Pre(
      $grpc.ServiceCall $call,
      $async.Future<$0.DisconnectSynapseRequest> $request) async {
    return disconnectSynapse($call, await $request);
  }

  $async.Future<$0.DisconnectSynapseReply> disconnectSynapse(
      $grpc.ServiceCall call, $0.DisconnectSynapseRequest request);

  $async.Future<$0.SendSignalReply> sendSignal_Pre($grpc.ServiceCall $call,
      $async.Future<$0.SendSignalRequest> $request) async {
    return sendSignal($call, await $request);
  }

  $async.Future<$0.SendSignalReply> sendSignal(
      $grpc.ServiceCall call, $0.SendSignalRequest request);

  $async.Future<$0.BrainImpulseProto> askSignal_Pre($grpc.ServiceCall $call,
      $async.Future<$0.AskSignalRequest> $request) async {
    return askSignal($call, await $request);
  }

  $async.Future<$0.BrainImpulseProto> askSignal(
      $grpc.ServiceCall call, $0.AskSignalRequest request);

  $async.Stream<$0.BrainImpulseProto> propagateSignal_Pre(
      $grpc.ServiceCall $call,
      $async.Future<$0.SendSignalRequest> $request) async* {
    yield* propagateSignal($call, await $request);
  }

  $async.Stream<$0.BrainImpulseProto> propagateSignal(
      $grpc.ServiceCall call, $0.SendSignalRequest request);

  $async.Future<$0.LearnOutcomeReply> learnOutcome_Pre($grpc.ServiceCall $call,
      $async.Future<$0.LearnOutcomeRequest> $request) async {
    return learnOutcome($call, await $request);
  }

  $async.Future<$0.LearnOutcomeReply> learnOutcome(
      $grpc.ServiceCall call, $0.LearnOutcomeRequest request);
}
