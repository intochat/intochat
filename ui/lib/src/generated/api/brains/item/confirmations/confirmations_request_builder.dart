// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './item/with_plan_item_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\confirmations
class ConfirmationsRequestBuilder
    extends BaseRequestBuilder<ConfirmationsRequestBuilder> {
  /// Gets an item from the ApiSdk.brains.item.confirmations.item collection
  ///  [planId] Unique identifier of the item
  WithPlanItemRequestBuilder byPlanId(String planId) {
    var urlTplParams = Map.of(pathParameters);
    urlTplParams.putIfAbsent('planId', () => planId);
    return WithPlanItemRequestBuilder(urlTplParams, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  ConfirmationsRequestBuilder clone() {
    return ConfirmationsRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [ConfirmationsRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  ConfirmationsRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/confirmations",
        pathParameters,
      );

  /// Instantiates a new [ConfirmationsRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  ConfirmationsRequestBuilder.withUrl(
    String rawUrl,
    RequestAdapter requestAdapter,
  ) : super(requestAdapter, "{+baseurl}/brains/{brain%2Did}/confirmations", {
        RequestInformation.rawUrlKey: rawUrl,
      });
}
