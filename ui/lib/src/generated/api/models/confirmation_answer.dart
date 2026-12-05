// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class ConfirmationAnswer implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The approve property
    bool? approve;
    ///  The optionIndex property
    int? optionIndex;
    /// Instantiates a new [ConfirmationAnswer] and sets the default values.
    ConfirmationAnswer() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static ConfirmationAnswer createFromDiscriminatorValue(ParseNode parseNode) {
        return ConfirmationAnswer();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['approve'] = (node) => approve = node.getBoolValue();
        deserializerMap['optionIndex'] = (node) => optionIndex = node.getIntValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeBoolValue('approve', value:approve);
        writer.writeIntValue('optionIndex', optionIndex);
        writer.writeAdditionalData(additionalData);
    }
}
