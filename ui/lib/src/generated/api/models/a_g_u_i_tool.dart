// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './json_element.dart';

/// auto generated
class AGUITool implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The description property
    String? description;
    ///  The metadata property
    JsonElement? metadata;
    ///  The name property
    String? name;
    ///  The parameters property
    JsonElement? parameters;
    /// Instantiates a new [AGUITool] and sets the default values.
    AGUITool() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static AGUITool createFromDiscriminatorValue(ParseNode parseNode) {
        return AGUITool();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['description'] = (node) => description = node.getStringValue();
        deserializerMap['metadata'] = (node) => metadata = node.getObjectValue<JsonElement>(JsonElement.createFromDiscriminatorValue);
        deserializerMap['name'] = (node) => name = node.getStringValue();
        deserializerMap['parameters'] = (node) => parameters = node.getObjectValue<JsonElement>(JsonElement.createFromDiscriminatorValue);
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeStringValue('description', description);
        writer.writeObjectValue<JsonElement>('metadata', metadata);
        writer.writeStringValue('name', name);
        writer.writeObjectValue<JsonElement>('parameters', parameters);
        writer.writeAdditionalData(additionalData);
    }
}
