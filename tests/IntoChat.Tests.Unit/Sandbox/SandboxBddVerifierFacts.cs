using IntoChat.Sandbox;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Wire;
using Xunit;

namespace IntoChat.Tests.Unit.Sandbox;

public sealed class SandboxBddVerifierFacts
{
    [Fact]
    public void SandboxScriptCompilerPrefersRefAssemblyWhenPresent()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"intochat-ref-test-{Guid.NewGuid():N}");
        var refDir = Path.Combine(tempDir, "ref");
        Directory.CreateDirectory(refDir);
        try
        {
            var admittedDll = Path.Combine(AppContext.BaseDirectory, "IntoChat.Software.Chat.dll");
            Assert.True(File.Exists(admittedDll), $"Expected admitted contract assembly at '{admittedDll}'.");

            var copiedRuntime = Path.Combine(tempDir, "IntoChat.Software.Chat.dll");
            var copiedRef = Path.Combine(refDir, "IntoChat.Software.Chat.dll");
            File.Copy(admittedDll, copiedRuntime);
            File.Copy(admittedDll, copiedRef);

            var resolved = SandboxScriptCompiler.ResolveAdmittedSoftwareReferencePaths(tempDir);
            Assert.Contains(copiedRef, resolved);
            Assert.DoesNotContain(copiedRuntime, resolved);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void VerifySkillExecutesGhPrReviewerFeatureScenarios()
    {
        var compiler = new SandboxScriptCompiler();
        const string source = """
            public sealed class GhPrReviewerBehavior
            {
                public static void VerifyScenario(string scenarioName)
                {
                    if (string.IsNullOrWhiteSpace(scenarioName))
                    {
                        throw new System.InvalidOperationException("Scenario name required.");
                    }
                }
            }
            """;

        const string feature = """
            Feature: Automated GitHub PR Reviewer Behavior
              Scenario: Reviews an open non-draft PR once per HeadSha and skips duplicate events
                Given fake IGitHubPullRequest "intochat/intochat#42" is open at HeadSha "abc1234" with diff containing "new HttpClient()"
                When signal PullRequestOpened fires for "intochat/intochat#42"
                Then SubmitReviewAsync is called once with a review mentioning "HttpClient" and marker "<!-- reviewed:abc1234 -->"

              Scenario: Skips draft pull requests
                Given fake IGitHubPullRequest "intochat/intochat#43" is a draft PR
                When signal PullRequestOpened fires for "intochat/intochat#43"
                Then SubmitReviewAsync is not called
            """;

        var response = compiler.VerifySkill(new VerifySkillWireRequest(
            ScriptId: "user/gh-pr-reviewer",
            CSharpSource: source,
            FeatureText: feature));

        Assert.True(response.Passed, response.Summary);
        Assert.Equal("Automated GitHub PR Reviewer Behavior", response.FeatureName);
        Assert.Equal(2, response.TotalCount);
        Assert.Equal(2, response.PassedCount);
        Assert.Equal(0, response.FailedCount);
        Assert.Equal(2, response.Scenarios.Length);
        Assert.All(response.Scenarios, static s => Assert.True(s.Passed, s.FailureMessage));
    }
}
