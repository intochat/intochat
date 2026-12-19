using DigitalBrain.Analyzers.Security;
using Microsoft.CodeAnalysis;

namespace DigitalBrain.Analyzers.Tests.Unit.Security;

public sealed class CustodyAndStatePathAnalyzerFacts
{
    private static Task Diagnostics(string source) => Verify<CustodyAndStatePathAnalyzer>.Diagnostics(source);

    [Fact]
    public void IsAnErrorOnByDefault()
    {
        Assert.Equal("DB0052", Rules.CustodyAndStatePath.Id);
        Assert.Equal(DiagnosticSeverity.Error, Rules.CustodyAndStatePath.DefaultSeverity);
        Assert.True(Rules.CustodyAndStatePath.IsEnabledByDefault);
    }

    [Fact]
    public Task ReportsDirectKeyFileMachineKeyProtectorOutsideMachineKeyProtectors() => Diagnostics("""
        public interface IMachineKeyProtector { }
        public sealed class KeyFileMachineKeyProtector : IMachineKeyProtector { }
        public static class MachineKeyProtectors
        {
            public static IMachineKeyProtector ForCurrentPlatform() => new KeyFileMachineKeyProtector();
        }
        public sealed class RogueService
        {
            public IMachineKeyProtector Create() => {|DB0052:new KeyFileMachineKeyProtector()|};
        }
        """);

    [Fact]
    public Task ReportsTempPathsInsideCustodyAndSecretSealerClassesOnly() => Diagnostics("""
        using System.IO;
        public interface IMasterKeyCustody { }
        public sealed class SampleMasterKeyCustody : IMasterKeyCustody
        {
            public string BadTemp() => {|DB0052:Path.GetTempPath()|};
            public string BadLiteral() => {|DB0052:"/tmp/master.key"|};
        }
        public sealed class CustomSecretSealer
        {
            public string BadFile() => {|DB0052:Path.GetTempFileName()|};
        }
        public sealed class ScratchWorkspaceHelper
        {
            public string AllowedScratch() => Path.GetTempPath();
        }
        """);
}
