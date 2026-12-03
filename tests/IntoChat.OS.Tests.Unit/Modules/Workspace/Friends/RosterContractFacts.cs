using IntoChat.OS.Modules.Friends;

namespace IntoChat.OS.Tests.Unit.Modules.Workspace.Friends;

public sealed class RosterContractFacts
{
    [Fact]
    public void RosterUnifiesHumanFriendsAndInstalledSpecialists()
    {
        var human = new RosterContact("@jeff", "Jeff", RosterContactKind.HumanFriend, null, "online", ["dm", "room"]);
        var specialist = new RosterContact("@csharp-dev", "C# Dev", RosterContactKind.InstalledSpecialist, "code", "ready", ["code", "review"], SourceExperienceId: "into-chat/software-engineering");

        Assert.Equal(RosterContactKind.HumanFriend, human.Kind);
        Assert.Equal(RosterContactKind.InstalledSpecialist, specialist.Kind);
        Assert.Equal("into-chat/software-engineering", specialist.SourceExperienceId);
        Assert.Equal("brain-1/main", IRoster.Key("brain-1"));
    }
}
