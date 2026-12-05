// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class BrainSelection implements AdditionalDataHolder, Parsable {
    ///  The accountId property
    String? accountId;
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The brainId property
    String? brainId;
    /// Instantiates a new [BrainSelection] and sets the default values.
    BrainSelection() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static BrainSelection createFromDiscriminatorValue(ParseNode parseNode) {
        return BrainSelection();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['accountId'] = (node) => accountId = node.getStringValue();
        deserializerMap['brainId'] = (node) => brainId = node.getStringValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeStringValue('accountId', accountId);
        writer.writeStringValue('brainId', brainId);
        writer.writeAdditionalData(additionalData);
    }
}
