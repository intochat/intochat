// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class BrowserUnavailable implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The name property
    String? name;
    ///  The reason property
    String? reason;
    /// Instantiates a new [BrowserUnavailable] and sets the default values.
    BrowserUnavailable() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static BrowserUnavailable createFromDiscriminatorValue(ParseNode parseNode) {
        return BrowserUnavailable();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['name'] = (node) => name = node.getStringValue();
        deserializerMap['reason'] = (node) => reason = node.getStringValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeStringValue('name', name);
        writer.writeStringValue('reason', reason);
        writer.writeAdditionalData(additionalData);
    }
}
