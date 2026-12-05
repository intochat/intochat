// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './a_g_u_i_context.dart';
import './a_g_u_i_resume.dart';
import './a_g_u_i_tool.dart';
import './json_element.dart';

/// auto generated
class RunAgentInput implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The context property
    Iterable<AGUIContext>? context;
    ///  The forwardedProps property
    JsonElement? forwardedProps;
    ///  The messages property
    UntypedNode? messages;
    ///  The parentRunId property
    String? parentRunId;
    ///  The protocolVersion property
    String? protocolVersion;
    ///  The resume property
    Iterable<AGUIResume>? resume;
    ///  The runId property
    String? runId;
    ///  The state property
    JsonElement? state;
    ///  The threadId property
    String? threadId;
    ///  The tools property
    Iterable<AGUITool>? tools;
    /// Instantiates a new [RunAgentInput] and sets the default values.
    RunAgentInput() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static RunAgentInput createFromDiscriminatorValue(ParseNode parseNode) {
        return RunAgentInput();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['context'] = (node) => context = node.getCollectionOfObjectValues<AGUIContext>(AGUIContext.createFromDiscriminatorValue);
        deserializerMap['forwardedProps'] = (node) => forwardedProps = node.getObjectValue<JsonElement>(JsonElement.createFromDiscriminatorValue);
        deserializerMap['messages'] = (node) => messages = node.getObjectValue<UntypedNode>(UntypedNode.createFromDiscriminatorValue);
        deserializerMap['parentRunId'] = (node) => parentRunId = node.getStringValue();
        deserializerMap['protocolVersion'] = (node) => protocolVersion = node.getStringValue();
        deserializerMap['resume'] = (node) => resume = node.getCollectionOfObjectValues<AGUIResume>(AGUIResume.createFromDiscriminatorValue);
        deserializerMap['runId'] = (node) => runId = node.getStringValue();
        deserializerMap['state'] = (node) => state = node.getObjectValue<JsonElement>(JsonElement.createFromDiscriminatorValue);
        deserializerMap['threadId'] = (node) => threadId = node.getStringValue();
        deserializerMap['tools'] = (node) => tools = node.getCollectionOfObjectValues<AGUITool>(AGUITool.createFromDiscriminatorValue);
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeCollectionOfObjectValues<AGUIContext>('context', context);
        writer.writeObjectValue<JsonElement>('forwardedProps', forwardedProps);
        writer.writeObjectValue<UntypedNode>('messages', messages);
        writer.writeStringValue('parentRunId', parentRunId);
        writer.writeStringValue('protocolVersion', protocolVersion);
        writer.writeCollectionOfObjectValues<AGUIResume>('resume', resume);
        writer.writeStringValue('runId', runId);
        writer.writeObjectValue<JsonElement>('state', state);
        writer.writeStringValue('threadId', threadId);
        writer.writeCollectionOfObjectValues<AGUITool>('tools', tools);
        writer.writeAdditionalData(additionalData);
    }
}
