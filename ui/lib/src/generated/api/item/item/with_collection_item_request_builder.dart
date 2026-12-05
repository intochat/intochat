// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './item/with_key_item_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \{handle}\{collection}
class WithCollectionItemRequestBuilder extends BaseRequestBuilder<WithCollectionItemRequestBuilder> {
    /// Gets an item from the ApiSdk.item.item.item collection
    ///  [key] Unique identifier of the item
    WithKeyItemRequestBuilder byKey(String key) {
        var urlTplParams = Map.of(pathParameters);
        urlTplParams.putIfAbsent('key', () => key);
        return WithKeyItemRequestBuilder(urlTplParams, requestAdapter);
    }
    /// Clones the requestbuilder.
    @override
    WithCollectionItemRequestBuilder clone() {
        return WithCollectionItemRequestBuilder(pathParameters, requestAdapter);
    }
    /// Instantiates a new [WithCollectionItemRequestBuilder] and sets the default values.
    ///  [pathParameters] Path parameters for the request
    ///  [requestAdapter] The request adapter to use to execute the requests.
    WithCollectionItemRequestBuilder(Map<String, dynamic> pathParameters, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/{handle}/{collection}", pathParameters) ;
    /// Instantiates a new [WithCollectionItemRequestBuilder] and sets the default values.
    ///  [rawUrl] The raw URL to use for the request builder.
    ///  [requestAdapter] The request adapter to use to execute the requests.
    WithCollectionItemRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/{handle}/{collection}", {RequestInformation.rawUrlKey : rawUrl}) ;
}
