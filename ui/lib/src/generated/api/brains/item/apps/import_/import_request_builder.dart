// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import '../../../../models/app_bundle.dart';
import './import_request_builder_post_query_parameters.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\apps\import
class ImportRequestBuilder extends BaseRequestBuilder<ImportRequestBuilder> {
  /// Clones the requestbuilder.
  @override
  ImportRequestBuilder clone() {
    return ImportRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [ImportRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  ImportRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/apps/import{?consent*}",
        pathParameters,
      );

  /// Instantiates a new [ImportRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  ImportRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/apps/import{?consent*}",
        {RequestInformation.rawUrlKey: rawUrl},
      );

  ///  [body] The request body
  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  Future<Iterable<int>?> postAsync(
    AppBundle body, [
    void Function(
      RequestConfiguration<ImportRequestBuilderPostQueryParameters>,
    )?
    requestConfiguration,
  ]) async {
    var requestInfo = toPostRequestInformation(body, requestConfiguration);
    return await requestAdapter.sendPrimitiveCollection<int>(requestInfo, {});
  }

  ///  [body] The request body
  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  RequestInformation toPostRequestInformation(
    AppBundle body, [
    void Function(
      RequestConfiguration<ImportRequestBuilderPostQueryParameters>,
    )?
    requestConfiguration,
  ]) {
    var requestInfo = RequestInformation(
      httpMethod: HttpMethod.post,
      urlTemplate: urlTemplate,
      pathParameters: pathParameters,
    );
    requestInfo.configure<ImportRequestBuilderPostQueryParameters>(
      requestConfiguration,
      () => ImportRequestBuilderPostQueryParameters(),
    );
    requestInfo.setContentFromParsable(
      requestAdapter,
      'application/json',
      body,
    );
    return requestInfo;
  }
}
