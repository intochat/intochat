// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './connect/connect_request_builder.dart';
import './device/device_request_builder.dart';
import './disconnect/disconnect_request_builder.dart';
import './item/with_connection_item_request_builder.dart';
import './login/login_request_builder.dart';
import './probe/probe_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\connections\{connection-id}
class ConnectionItemRequestBuilder
    extends BaseRequestBuilder<ConnectionItemRequestBuilder> {
  ///  The connect property
  ConnectRequestBuilder get connect {
    return ConnectRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The device property
  DeviceRequestBuilder get device {
    return DeviceRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The disconnect property
  DisconnectRequestBuilder get disconnect {
    return DisconnectRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The login property
  LoginRequestBuilder get login {
    return LoginRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The probe property
  ProbeRequestBuilder get probe {
    return ProbeRequestBuilder(pathParameters, requestAdapter);
  }

  /// Gets an item from the ApiSdk.brains.item.connections.item.item collection
  ///  [connectionId] Unique identifier of the item
  WithConnectionItemRequestBuilder byConnectionId(String connectionId) {
    var urlTplParams = Map.of(pathParameters);
    urlTplParams.putIfAbsent('connectionId', () => connectionId);
    return WithConnectionItemRequestBuilder(urlTplParams, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  ConnectionItemRequestBuilder clone() {
    return ConnectionItemRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [ConnectionItemRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  ConnectionItemRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/connections/{connection%2Did}",
        pathParameters,
      );

  /// Instantiates a new [ConnectionItemRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  ConnectionItemRequestBuilder.withUrl(
    String rawUrl,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/connections/{connection%2Did}",
        {RequestInformation.rawUrlKey: rawUrl},
      );
}
