# Dynamic Screen
Role: VibeOS
Shipped: true
Operations: compose, fork, act

Runtime-composed VibeOS dynamic screen neuron (`screen.dynamic`). Accepts a `ComposedViewSpec`
validated fail-closed by `DynamicScreenGate` against the runtime `DesignComponentCatalog` allow-list
and explicit consented `[EntityContract]` `ActionBinding` entries.
