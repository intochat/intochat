// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './json_element.dart';

/// auto generated
class AGUIResume implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The interruptId property
    String? interruptId;
    ///  The metadata property
    JsonElement? metadata;
    ///  The payload property
    JsonElement? payload;
    ///  The status property
    String? status;
    /// Instantiates a new [AGUIResume] and sets the default values.
    AGUIResume() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static AGUIResume createFromDiscriminatorValue(ParseNode parseNode) {
        return AGUIResume();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['interruptId'] = (node) => interruptId = node.getStringValue();
        deserializerMap['metadata'] = (node) => metadata = node.getObjectValue<JsonElement>(JsonElement.createFromDiscriminatorValue);
        deserializerMap['payload'] = (node) => payload = node.getObjectValue<JsonElement>(JsonElement.createFromDiscriminatorValue);
        deserializerMap['status'] = (node) => status = node.getStringValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeStringValue('interruptId', interruptId);
        writer.writeObjectValue<JsonElement>('metadata', metadata);
        writer.writeObjectValue<JsonElement>('payload', payload);
        writer.writeStringValue('status', status);
        writer.writeAdditionalData(additionalData);
    }
}
