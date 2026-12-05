// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class NodeRequestBuilderGetQueryParameters implements AbstractQueryParameters {
    /// @QueryParameter('kind')
    String? kind;
    /// @QueryParameter('name')
    String? name;
    /// Extracts the query parameters into a map for the URI template parsing.
    @override
    Map<String, dynamic> toMap() {
        return {
            'kind' : kind,
            'name' : name,
        };
    }
}
