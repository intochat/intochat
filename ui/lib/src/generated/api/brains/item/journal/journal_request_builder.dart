// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './tail/tail_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\journal
class JournalRequestBuilder extends BaseRequestBuilder<JournalRequestBuilder> {
  ///  The tail property
  TailRequestBuilder get tail {
    return TailRequestBuilder(pathParameters, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  JournalRequestBuilder clone() {
    return JournalRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [JournalRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  JournalRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/journal",
        pathParameters,
      );

  /// Instantiates a new [JournalRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  JournalRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(requestAdapter, "{+baseurl}/brains/{brain%2Did}/journal", {
        RequestInformation.rawUrlKey: rawUrl,
      });
}
