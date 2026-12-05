// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './item/with_brain_item_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \google\gmail\watch
class WatchRequestBuilder extends BaseRequestBuilder<WatchRequestBuilder> {
    /// Gets an item from the ApiSdk.google.gmail.watch.item collection
    ///  [brainId] Unique identifier of the item
    WithBrainItemRequestBuilder byBrainId(String brainId) {
        var urlTplParams = Map.of(pathParameters);
        urlTplParams.putIfAbsent('brainId', () => brainId);
        return WithBrainItemRequestBuilder(urlTplParams, requestAdapter);
    }
    /// Clones the requestbuilder.
    @override
    WatchRequestBuilder clone() {
        return WatchRequestBuilder(pathParameters, requestAdapter);
    }
    /// Instantiates a new [WatchRequestBuilder] and sets the default values.
    ///  [pathParameters] Path parameters for the request
    ///  [requestAdapter] The request adapter to use to execute the requests.
    WatchRequestBuilder(Map<String, dynamic> pathParameters, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/google/gmail/watch", pathParameters) ;
    /// Instantiates a new [WatchRequestBuilder] and sets the default values.
    ///  [rawUrl] The raw URL to use for the request builder.
    ///  [requestAdapter] The request adapter to use to execute the requests.
    WatchRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/google/gmail/watch", {RequestInformation.rawUrlKey : rawUrl}) ;
}
