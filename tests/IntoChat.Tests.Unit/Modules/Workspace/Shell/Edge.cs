using DigitalBrain;
namespace IntoChat.Modules.Flutter;

// What the authenticated edge stamps on a person's request: TestOS calls carry no caller of their own, and a field or view refuses
// a call with none.
internal static class Edge
{
    public static IDisposable AsPerson(string brain = "owner") => IntoChat.Tests.TestEdge.Authority.Enter(IntoChat.Tests.TestEdge.Authority.Person("person", "person", new BrainId(brain)));
}
