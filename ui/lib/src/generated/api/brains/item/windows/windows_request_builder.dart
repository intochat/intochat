// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './device/device_request_builder.dart';
import './folders/folders_request_builder.dart';
import './item/with_machine_item_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\windows
class WindowsRequestBuilder extends BaseRequestBuilder<WindowsRequestBuilder> {
  ///  The device property
  DeviceRequestBuilder get device {
    return DeviceRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The folders property
  FoldersRequestBuilder get folders {
    return FoldersRequestBuilder(pathParameters, requestAdapter);
  }

  /// Gets an item from the ApiSdk.brains.item.windows.item collection
  ///  [machineId] Unique identifier of the item
  WithMachineItemRequestBuilder byMachineId(String machineId) {
    var urlTplParams = Map.of(pathParameters);
    urlTplParams.putIfAbsent('machineId', () => machineId);
    return WithMachineItemRequestBuilder(urlTplParams, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  WindowsRequestBuilder clone() {
    return WindowsRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [WindowsRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  WindowsRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/windows",
        pathParameters,
      );

  /// Instantiates a new [WindowsRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  WindowsRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(requestAdapter, "{+baseurl}/brains/{brain%2Did}/windows", {
        RequestInformation.rawUrlKey: rawUrl,
      });
}
