// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class ProblemReportInput implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The intentId property
    String? intentId;
    ///  The message property
    String? message;
    /// Instantiates a new [ProblemReportInput] and sets the default values.
    ProblemReportInput() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static ProblemReportInput createFromDiscriminatorValue(ParseNode parseNode) {
        return ProblemReportInput();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['intentId'] = (node) => intentId = node.getStringValue();
        deserializerMap['message'] = (node) => message = node.getStringValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeStringValue('intentId', intentId);
        writer.writeStringValue('message', message);
        writer.writeAdditionalData(additionalData);
    }
}
