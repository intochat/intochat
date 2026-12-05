// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './item/with_blob_item_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \ai\attachments\blob
class BlobRequestBuilder extends BaseRequestBuilder<BlobRequestBuilder> {
    /// Gets an item from the ApiSdk.ai.attachments.blob.item collection
    ///  [blobId] Unique identifier of the item
    WithBlobItemRequestBuilder byBlobId(String blobId) {
        var urlTplParams = Map.of(pathParameters);
        urlTplParams.putIfAbsent('blobId', () => blobId);
        return WithBlobItemRequestBuilder(urlTplParams, requestAdapter);
    }
    /// Clones the requestbuilder.
    @override
    BlobRequestBuilder clone() {
        return BlobRequestBuilder(pathParameters, requestAdapter);
    }
    /// Instantiates a new [BlobRequestBuilder] and sets the default values.
    ///  [pathParameters] Path parameters for the request
    ///  [requestAdapter] The request adapter to use to execute the requests.
    BlobRequestBuilder(Map<String, dynamic> pathParameters, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/ai/attachments/blob", pathParameters) ;
    /// Instantiates a new [BlobRequestBuilder] and sets the default values.
    ///  [rawUrl] The raw URL to use for the request builder.
    ///  [requestAdapter] The request adapter to use to execute the requests.
    BlobRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/ai/attachments/blob", {RequestInformation.rawUrlKey : rawUrl}) ;
}
