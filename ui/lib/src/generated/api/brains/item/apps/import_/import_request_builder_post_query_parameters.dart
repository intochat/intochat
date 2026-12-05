// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class ImportRequestBuilderPostQueryParameters implements AbstractQueryParameters {
    /// @QueryParameter('consent')
    String? consent;
    /// Extracts the query parameters into a map for the URI template parsing.
    @override
    Map<String, dynamic> toMap() {
        return {
            'consent' : consent,
        };
    }
}
