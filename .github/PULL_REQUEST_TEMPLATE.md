## Linked Issue

Closes #

## Summary & Architectural Fit

- What changed and why:
- Trash deleted / net LOC impact:

## Mandatory Verification Evidence

- [ ] `dotnet build IntoChat.slnx -c Release` (or targeted `.csproj` + architecture ratchets)
- [ ] `dotnet test --project tests/IntoChat.Architecture.Tests.Unit/IntoChat.Architecture.Tests.Unit.csproj -c Release`
- [ ] Affected `*.Tests.{Unit,Integration}` passed
- [ ] Native AOT check (`-p:IntoChatOSAot=true`) passed *(if touching Kernel, DI, Orleans codecs, or serialization)*
- [ ] Flutter wire/token parity & tests passed *(if touching `ui/`, `design/`, or `sdk/IntoChat.Sdk.UI/`)*
- [ ] `intochat/cloud` unit tests passed *(if touching `IntoChat.Sdk.Cloud`, `IntoChat.Sdk.Connectors`, or `IntoChatOS:Software:*`)*

### Verbatim Verification Output

```text
Paste exact commands and pass/fail counts here.
```
