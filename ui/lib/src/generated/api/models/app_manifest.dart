// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './app_agent.dart';
import './app_operation.dart';
import './app_requirements.dart';
import './app_setting.dart';
import './app_slot.dart';
import './app_toolbar_entry.dart';

/// auto generated
class AppManifest implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The agent property
    AppAgent? agent;
    ///  The category property
    String? category;
    ///  The description property
    String? description;
    ///  The dock property
    int? dock;
    ///  The headless property
    bool? headless;
    ///  The icon property
    String? icon;
    ///  The launch property
    int? launch;
    ///  The operations property
    Iterable<AppOperation>? operations;
    ///  The requires property
    AppRequirements? requires;
    ///  The settings property
    Iterable<AppSetting>? settings;
    ///  The sideWidth property
    double? sideWidth;
    ///  The slots property
    Iterable<AppSlot>? slots;
    ///  The studio property
    bool? studio;
    ///  The title property
    String? title;
    ///  The toolbar property
    Iterable<AppToolbarEntry>? toolbar;
    /// Instantiates a new [AppManifest] and sets the default values.
    AppManifest() :  
        additionalData = {},
        headless = false,
        launch = 0,
        studio = false;
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static AppManifest createFromDiscriminatorValue(ParseNode parseNode) {
        return AppManifest();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['agent'] = (node) => agent = node.getObjectValue<AppAgent>(AppAgent.createFromDiscriminatorValue);
        deserializerMap['category'] = (node) => category = node.getStringValue();
        deserializerMap['description'] = (node) => description = node.getStringValue();
        deserializerMap['dock'] = (node) => dock = node.getIntValue();
        deserializerMap['headless'] = (node) => headless = node.getBoolValue();
        deserializerMap['icon'] = (node) => icon = node.getStringValue();
        deserializerMap['launch'] = (node) => launch = node.getIntValue();
        deserializerMap['operations'] = (node) => operations = node.getCollectionOfObjectValues<AppOperation>(AppOperation.createFromDiscriminatorValue);
        deserializerMap['requires'] = (node) => requires = node.getObjectValue<AppRequirements>(AppRequirements.createFromDiscriminatorValue);
        deserializerMap['settings'] = (node) => settings = node.getCollectionOfObjectValues<AppSetting>(AppSetting.createFromDiscriminatorValue);
        deserializerMap['sideWidth'] = (node) => sideWidth = node.getDoubleValue();
        deserializerMap['slots'] = (node) => slots = node.getCollectionOfObjectValues<AppSlot>(AppSlot.createFromDiscriminatorValue);
        deserializerMap['studio'] = (node) => studio = node.getBoolValue();
        deserializerMap['title'] = (node) => title = node.getStringValue();
        deserializerMap['toolbar'] = (node) => toolbar = node.getCollectionOfObjectValues<AppToolbarEntry>(AppToolbarEntry.createFromDiscriminatorValue);
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeObjectValue<AppAgent>('agent', agent);
        writer.writeStringValue('category', category);
        writer.writeStringValue('description', description);
        writer.writeIntValue('dock', dock);
        writer.writeBoolValue('headless', value:headless);
        writer.writeStringValue('icon', icon);
        writer.writeIntValue('launch', launch);
        writer.writeCollectionOfObjectValues<AppOperation>('operations', operations);
        writer.writeObjectValue<AppRequirements>('requires', requires);
        writer.writeCollectionOfObjectValues<AppSetting>('settings', settings);
        writer.writeDoubleValue('sideWidth', sideWidth);
        writer.writeCollectionOfObjectValues<AppSlot>('slots', slots);
        writer.writeBoolValue('studio', value:studio);
        writer.writeStringValue('title', title);
        writer.writeCollectionOfObjectValues<AppToolbarEntry>('toolbar', toolbar);
        writer.writeAdditionalData(additionalData);
    }
}
