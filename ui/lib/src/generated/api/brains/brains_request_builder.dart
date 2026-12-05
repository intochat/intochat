// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './item/brain_item_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains
class BrainsRequestBuilder extends BaseRequestBuilder<BrainsRequestBuilder> {
    /// Gets an item from the ApiSdk.brains.item collection
    ///  [brainId] Unique identifier of the item
    BrainItemRequestBuilder byBrainId(String brainId) {
        var urlTplParams = Map.of(pathParameters);
        urlTplParams.putIfAbsent('brain%2Did', () => brainId);
        return BrainItemRequestBuilder(urlTplParams, requestAdapter);
    }
    /// Clones the requestbuilder.
    @override
    BrainsRequestBuilder clone() {
        return BrainsRequestBuilder(pathParameters, requestAdapter);
    }
    /// Instantiates a new [BrainsRequestBuilder] and sets the default values.
    ///  [pathParameters] Path parameters for the request
    ///  [requestAdapter] The request adapter to use to execute the requests.
    BrainsRequestBuilder(Map<String, dynamic> pathParameters, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/brains", pathParameters) ;
    /// Instantiates a new [BrainsRequestBuilder] and sets the default values.
    ///  [rawUrl] The raw URL to use for the request builder.
    ///  [requestAdapter] The request adapter to use to execute the requests.
    BrainsRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/brains", {RequestInformation.rawUrlKey : rawUrl}) ;
}
