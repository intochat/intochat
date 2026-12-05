// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class AppSlot implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The binds property
    String? binds;
    ///  The capability property
    String? capability;
    ///  The connector property
    String? connector;
    ///  The name property
    String? name;
    ///  The required property
    bool? required_;
    /// Instantiates a new [AppSlot] and sets the default values.
    AppSlot() :  
        additionalData = {},
        connector = '',
        required_ = true;
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static AppSlot createFromDiscriminatorValue(ParseNode parseNode) {
        return AppSlot();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['binds'] = (node) => binds = node.getStringValue();
        deserializerMap['capability'] = (node) => capability = node.getStringValue();
        deserializerMap['connector'] = (node) => connector = node.getStringValue();
        deserializerMap['name'] = (node) => name = node.getStringValue();
        deserializerMap['required'] = (node) => required_ = node.getBoolValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeStringValue('binds', binds);
        writer.writeStringValue('capability', capability);
        writer.writeStringValue('connector', connector);
        writer.writeStringValue('name', name);
        writer.writeBoolValue('required', value:required_);
        writer.writeAdditionalData(additionalData);
    }
}
