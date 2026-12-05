// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class NotificationsRequestBuilderGetQueryParameters implements AbstractQueryParameters {
    /// @QueryParameter('limit')
    int? limit = 50;
    /// @QueryParameter('unreadOnly')
    bool? unreadOnly = false;
    /// Extracts the query parameters into a map for the URI template parsing.
    @override
    Map<String, dynamic> toMap() {
        return {
            'limit' : limit,
            'unreadOnly' : unreadOnly,
        };
    }
}
