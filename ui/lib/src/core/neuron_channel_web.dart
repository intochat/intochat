import 'package:grpc/grpc_connection_interface.dart' show ClientChannelBase;
import 'package:grpc/grpc_web.dart';

ClientChannelBase createNeuronChannel(Uri baseUri) =>
    GrpcWebClientChannel.xhr(baseUri);

CallOptions platformCallOptions() => WebCallOptions(withCredentials: true);
