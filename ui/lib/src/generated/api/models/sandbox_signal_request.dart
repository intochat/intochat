// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class SandboxSignalRequest implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The payloadJson property
    String? payloadJson;
    ///  The signalName property
    String? signalName;
    /// Instantiates a new [SandboxSignalRequest] and sets the default values.
    SandboxSignalRequest() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static SandboxSignalRequest createFromDiscriminatorValue(ParseNode parseNode) {
        return SandboxSignalRequest();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['payloadJson'] = (node) => payloadJson = node.getStringValue();
        deserializerMap['signalName'] = (node) => signalName = node.getStringValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeStringValue('payloadJson', payloadJson);
        writer.writeStringValue('signalName', signalName);
        writer.writeAdditionalData(additionalData);
    }
}
