// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class BrowserConnect implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The name property
    String? name;
    ///  The port property
    int? port;
    ///  The sessionId property
    String? sessionId;
    /// Instantiates a new [BrowserConnect] and sets the default values.
    BrowserConnect() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static BrowserConnect createFromDiscriminatorValue(ParseNode parseNode) {
        return BrowserConnect();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['name'] = (node) => name = node.getStringValue();
        deserializerMap['port'] = (node) => port = node.getIntValue();
        deserializerMap['sessionId'] = (node) => sessionId = node.getStringValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeStringValue('name', name);
        writer.writeIntValue('port', port);
        writer.writeStringValue('sessionId', sessionId);
        writer.writeAdditionalData(additionalData);
    }
}
