// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class AppToolbarEntry implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The icon property
    String? icon;
    ///  The kind property
    String? kind;
    ///  The label property
    String? label;
    ///  The max property
    double? max;
    ///  The min property
    double? min;
    ///  The operation property
    String? operation;
    /// Instantiates a new [AppToolbarEntry] and sets the default values.
    AppToolbarEntry() :  
        additionalData = {},
        kind = 'button';
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static AppToolbarEntry createFromDiscriminatorValue(ParseNode parseNode) {
        return AppToolbarEntry();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['icon'] = (node) => icon = node.getStringValue();
        deserializerMap['kind'] = (node) => kind = node.getStringValue();
        deserializerMap['label'] = (node) => label = node.getStringValue();
        deserializerMap['max'] = (node) => max = node.getDoubleValue();
        deserializerMap['min'] = (node) => min = node.getDoubleValue();
        deserializerMap['operation'] = (node) => operation = node.getStringValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeStringValue('icon', icon);
        writer.writeStringValue('kind', kind);
        writer.writeStringValue('label', label);
        writer.writeDoubleValue('max', max);
        writer.writeDoubleValue('min', min);
        writer.writeStringValue('operation', operation);
        writer.writeAdditionalData(additionalData);
    }
}
