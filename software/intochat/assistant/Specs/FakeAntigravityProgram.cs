using Xunit;

namespace IntoChat.Software.Assistant.Specs;

/// <summary>
/// A stand-in for the vendor's <c>agy</c> program. It writes down how it was started and answers "pong".
/// </summary>
internal sealed class FakeAntigravityProgram : IDisposable
{
    private readonly DirectoryInfo _root;

    public FakeAntigravityProgram()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The stand-in program is a shell script.");
        _root = Directory.CreateTempSubdirectory("intochat-fake-agy-");
        var program = Path.Combine(SearchPath, "agy");
        File.WriteAllText(
            program,
            $$"""
            #!/bin/sh
            printf '%s\t%s\t%s\t%s\n' "$(pwd -P)" "$(ls -A | wc -l | tr -d ' ')" "$*" "$$" >> "{{StartsFile}}"
            case "$1" in
              usage) echo "Plan: test" ;;
              models) printf 'gemini-4-neon-low\tGemini Neon\nother-model\tOther Model\n' ;;
              *)
                cat > /dev/null
                echo '{"text":"pong"}'
                case "$*" in *endless-model*) exec sleep 60 ;; esac ;;
            esac
            """.ReplaceLineEndings("\n"));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    public string SearchPath => _root.FullName;

    private string StartsFile => Path.Combine(_root.FullName, "starts.txt");

    public IReadOnlyList<(string Folder, int Entries, string Arguments, int ProcessId)> Starts
        => File.Exists(StartsFile)
            ? [.. File.ReadAllLines(StartsFile).Select(static line => line.Split('\t')).Select(static p => (p[0], Number(p[1]), p[2], Number(p[3])))]
            : [];

    private static int Number(string text) => int.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    public void Dispose() => _root.Delete(recursive: true);
}
