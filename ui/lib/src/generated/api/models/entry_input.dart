// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './entry_kind.dart';

/// auto generated
class EntryInput implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The kind property
    EntryKind? kind;
    ///  The value property
    String? value;
    /// Instantiates a new [EntryInput] and sets the default values.
    EntryInput() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static EntryInput createFromDiscriminatorValue(ParseNode parseNode) {
        return EntryInput();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['kind'] = (node) => kind = node.getEnumValue<EntryKind>((stringValue) => EntryKind.values.where((enumVal) => enumVal.value == stringValue).firstOrNull);
        deserializerMap['value'] = (node) => value = node.getStringValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeEnumValue<EntryKind>('kind', kind, (e) => e?.value);
        writer.writeStringValue('value', value);
        writer.writeAdditionalData(additionalData);
    }
}
