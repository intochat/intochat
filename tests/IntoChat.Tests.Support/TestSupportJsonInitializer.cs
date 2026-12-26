using System.Runtime.CompilerServices;
using System.Text.Json.Serialization.Metadata;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;

namespace IntoChat.Tests.Support;

internal static class TestSupportJsonInitializer
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Initialize()
        => RuntimeProtocol.Register(new DefaultJsonTypeInfoResolver());
}
