// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class ClaimBrainRequest implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The displayName property
    String? displayName;
    ///  The mode property
    String? mode;
    ///  The password property
    String? password;
    ///  The principalId property
    String? principalId;
    /// Instantiates a new [ClaimBrainRequest] and sets the default values.
    ClaimBrainRequest() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static ClaimBrainRequest createFromDiscriminatorValue(ParseNode parseNode) {
        return ClaimBrainRequest();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['displayName'] = (node) => displayName = node.getStringValue();
        deserializerMap['mode'] = (node) => mode = node.getStringValue();
        deserializerMap['password'] = (node) => password = node.getStringValue();
        deserializerMap['principalId'] = (node) => principalId = node.getStringValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeStringValue('displayName', displayName);
        writer.writeStringValue('mode', mode);
        writer.writeStringValue('password', password);
        writer.writeStringValue('principalId', principalId);
        writer.writeAdditionalData(additionalData);
    }
}
