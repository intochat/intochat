using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.UI;

namespace IntoChat.Muncly;

[DefaultNeuronType("control.form")]
internal interface IMunclyFormControl : IScreen, IControl<FormProps>;
