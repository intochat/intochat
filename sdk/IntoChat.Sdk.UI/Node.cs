using System.Text.Json.Serialization;
using IntoChat.Sdk.UI.Nodes;

namespace IntoChat.Sdk.UI;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(Panel), "panel")]
[JsonDerivedType(typeof(SplitPane), "splitPane")]
[JsonDerivedType(typeof(Grid), "grid")]
[JsonDerivedType(typeof(Column), "column")]
[JsonDerivedType(typeof(Row), "row")]
[JsonDerivedType(typeof(Divider), "divider")]
[JsonDerivedType(typeof(TextBox), "textBox")]
[JsonDerivedType(typeof(Button), "button")]
[JsonDerivedType(typeof(IconButton), "iconButton")]
[JsonDerivedType(typeof(Toggle), "toggle")]
[JsonDerivedType(typeof(CheckBox), "checkBox")]
[JsonDerivedType(typeof(Select), "select")]
[JsonDerivedType(typeof(Slider), "slider")]
[JsonDerivedType(typeof(Tabs), "tabs")]
[JsonDerivedType(typeof(DataTable), "dataTable")]
[JsonDerivedType(typeof(Badge), "badge")]
[JsonDerivedType(typeof(StatusPill), "statusPill")]
[JsonDerivedType(typeof(Heading), "heading")]
[JsonDerivedType(typeof(Text), "text")]
[JsonDerivedType(typeof(Markdown), "markdown")]
[JsonDerivedType(typeof(CodeBlock), "codeBlock")]
[JsonDerivedType(typeof(ApprovalCard), "approvalCard")]
[JsonDerivedType(typeof(EmptyState), "emptyState")]
[JsonDerivedType(typeof(NeuronRef), "neuronRef")]
public abstract record Node;
