// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './app_command_spec.dart';
import './app_slot_spec.dart';

/// auto generated
class AppPackageNeeds implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The commands property
    Iterable<AppCommandSpec>? commands;
    ///  The schedules property
    Iterable<String>? schedules;
    ///  The signals property
    Iterable<String>? signals;
    ///  The slots property
    Iterable<AppSlotSpec>? slots;
    /// Instantiates a new [AppPackageNeeds] and sets the default values.
    AppPackageNeeds() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static AppPackageNeeds createFromDiscriminatorValue(ParseNode parseNode) {
        return AppPackageNeeds();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['commands'] = (node) => commands = node.getCollectionOfObjectValues<AppCommandSpec>(AppCommandSpec.createFromDiscriminatorValue);
        deserializerMap['schedules'] = (node) => schedules = node.getCollectionOfPrimitiveValues<String>();
        deserializerMap['signals'] = (node) => signals = node.getCollectionOfPrimitiveValues<String>();
        deserializerMap['slots'] = (node) => slots = node.getCollectionOfObjectValues<AppSlotSpec>(AppSlotSpec.createFromDiscriminatorValue);
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeCollectionOfObjectValues<AppCommandSpec>('commands', commands);
        writer.writeCollectionOfPrimitiveValues<String?>('schedules', schedules);
        writer.writeCollectionOfPrimitiveValues<String?>('signals', signals);
        writer.writeCollectionOfObjectValues<AppSlotSpec>('slots', slots);
        writer.writeAdditionalData(additionalData);
    }
}
