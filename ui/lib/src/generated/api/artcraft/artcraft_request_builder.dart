// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './catalogJson/catalog_json_request_builder.dart';
import './item/with_app_item_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \artcraft
class ArtcraftRequestBuilder extends BaseRequestBuilder<ArtcraftRequestBuilder> {
    ///  The catalogJson property
    CatalogJsonRequestBuilder get catalogJson {
        return CatalogJsonRequestBuilder(pathParameters, requestAdapter);
    }
    /// Gets an item from the ApiSdk.artcraft.item collection
    ///  [appId] Unique identifier of the item
    WithAppItemRequestBuilder byAppId(String appId) {
        var urlTplParams = Map.of(pathParameters);
        urlTplParams.putIfAbsent('appId', () => appId);
        return WithAppItemRequestBuilder(urlTplParams, requestAdapter);
    }
    /// Clones the requestbuilder.
    @override
    ArtcraftRequestBuilder clone() {
        return ArtcraftRequestBuilder(pathParameters, requestAdapter);
    }
    /// Instantiates a new [ArtcraftRequestBuilder] and sets the default values.
    ///  [pathParameters] Path parameters for the request
    ///  [requestAdapter] The request adapter to use to execute the requests.
    ArtcraftRequestBuilder(Map<String, dynamic> pathParameters, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/artcraft", pathParameters) ;
    /// Instantiates a new [ArtcraftRequestBuilder] and sets the default values.
    ///  [rawUrl] The raw URL to use for the request builder.
    ///  [requestAdapter] The request adapter to use to execute the requests.
    ArtcraftRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/artcraft", {RequestInformation.rawUrlKey : rawUrl}) ;
}
