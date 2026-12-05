// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './item/with_owner_item_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \secrets
class SecretsRequestBuilder extends BaseRequestBuilder<SecretsRequestBuilder> {
    /// Gets an item from the ApiSdk.secrets.item collection
    ///  [owner] Unique identifier of the item
    WithOwnerItemRequestBuilder byOwner(String owner) {
        var urlTplParams = Map.of(pathParameters);
        urlTplParams.putIfAbsent('owner', () => owner);
        return WithOwnerItemRequestBuilder(urlTplParams, requestAdapter);
    }
    /// Clones the requestbuilder.
    @override
    SecretsRequestBuilder clone() {
        return SecretsRequestBuilder(pathParameters, requestAdapter);
    }
    /// Instantiates a new [SecretsRequestBuilder] and sets the default values.
    ///  [pathParameters] Path parameters for the request
    ///  [requestAdapter] The request adapter to use to execute the requests.
    SecretsRequestBuilder(Map<String, dynamic> pathParameters, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/secrets", pathParameters) ;
    /// Instantiates a new [SecretsRequestBuilder] and sets the default values.
    ///  [rawUrl] The raw URL to use for the request builder.
    ///  [requestAdapter] The request adapter to use to execute the requests.
    SecretsRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/secrets", {RequestInformation.rawUrlKey : rawUrl}) ;
}
