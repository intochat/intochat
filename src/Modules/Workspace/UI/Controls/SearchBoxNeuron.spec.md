# Search box control

A control neuron: a WinUI-grade search / filter box with inline clear action. It owns its query text (or signals immediately when controlled)
and publishes Searched(Value). When its parent supplies SearchBoxProps.OnSearch (ICommandRedirect), the parent answers the search in the same call.
