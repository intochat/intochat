// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class ItemEscapedRequestBuilderGetQueryParameters implements AbstractQueryParameters {
    /// @QueryParameter('path')
    String? path;
    /// Extracts the query parameters into a map for the URI template parsing.
    @override
    Map<String, dynamic> toMap() {
        return {
            'path' : path,
        };
    }
}
