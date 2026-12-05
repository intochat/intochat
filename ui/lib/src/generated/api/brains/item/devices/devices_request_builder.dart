// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './compute/compute_request_builder.dart';
import './enrollment/enrollment_request_builder.dart';
import './item/with_machine_item_request_builder.dart';
import './link/link_request_builder.dart';
import './this_/this_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\devices
class DevicesRequestBuilder extends BaseRequestBuilder<DevicesRequestBuilder> {
    ///  The compute property
    ComputeRequestBuilder get compute {
        return ComputeRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The enrollment property
    EnrollmentRequestBuilder get enrollment {
        return EnrollmentRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The link property
    LinkRequestBuilder get link {
        return LinkRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The this property
    ThisRequestBuilder get this_ {
        return ThisRequestBuilder(pathParameters, requestAdapter);
    }
    /// Gets an item from the ApiSdk.brains.item.devices.item collection
    ///  [machineId] Unique identifier of the item
    WithMachineItemRequestBuilder byMachineId(String machineId) {
        var urlTplParams = Map.of(pathParameters);
        urlTplParams.putIfAbsent('machineId', () => machineId);
        return WithMachineItemRequestBuilder(urlTplParams, requestAdapter);
    }
    /// Clones the requestbuilder.
    @override
    DevicesRequestBuilder clone() {
        return DevicesRequestBuilder(pathParameters, requestAdapter);
    }
    /// Instantiates a new [DevicesRequestBuilder] and sets the default values.
    ///  [pathParameters] Path parameters for the request
    ///  [requestAdapter] The request adapter to use to execute the requests.
    DevicesRequestBuilder(Map<String, dynamic> pathParameters, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/brains/{brain%2Did}/devices", pathParameters) ;
    /// Instantiates a new [DevicesRequestBuilder] and sets the default values.
    ///  [rawUrl] The raw URL to use for the request builder.
    ///  [requestAdapter] The request adapter to use to execute the requests.
    DevicesRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/brains/{brain%2Did}/devices", {RequestInformation.rawUrlKey : rawUrl}) ;
}
