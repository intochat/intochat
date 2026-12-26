using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Access;
namespace IntoChat.Sdk.Identity.Access;

public interface ICallerAmbient
{
    Caller? Current { get; }
}

public interface ICallerCarrier : ICallerAmbient
{
    bool IsKernelActive { get; }

    IDisposable Enter(Caller? caller);

    IDisposable EnterKernelScope(bool clearCaller);
}
