#!/usr/bin/env -S dotnet --
#:property PublishAot=false
// The committed HTTP contract gate of IntoChat OS (https://intochat.io): openapi/openapi.json must equal the document the kernel generates at build time
// (dotnet-getdocument through Microsoft.Extensions.ApiDescription.Server, request delegate generator on, warnings as errors).
// Usage:
//   dotnet run eng/openapi.cs                 build the kernel, then fail on drift
//   dotnet run eng/openapi.cs -- --update     build the kernel, then rewrite openapi/openapi.json
//   dotnet run eng/openapi.cs -- --skip-build compare a document an earlier build generated
// Options: --configuration <Release|Debug> (default Release).

using System.Diagnostics;

var update = args.Contains("--update");
var skipBuild = args.Contains("--skip-build");
var configurationIndex = Array.IndexOf(args, "--configuration");
var configuration = configurationIndex >= 0 && configurationIndex + 1 < args.Length ? args[configurationIndex + 1] : "Release";

var engDirectory = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Path.Combine(Directory.GetCurrentDirectory(), "eng");
var root = Path.GetFullPath(Path.Combine(engDirectory, ".."));
var generated = Path.Combine(root, "artifacts", "openapi", "openapi.json");
var committed = Path.Combine(root, "openapi", "openapi.json");
const string Relative = "openapi/openapi.json";

if (!skipBuild)
{
    if (File.Exists(generated)) { File.Delete(generated); }
    var build = new ProcessStartInfo("dotnet") { WorkingDirectory = root, UseShellExecute = false };
    foreach (var argument in (string[])["build", Path.Combine("src", "IntoChat.OS.Kernel", "IntoChat.OS.Kernel.csproj"), "-c", configuration,
        "--no-incremental", "-p:CodeGraphRefresh=false", "-p:OpenApiGenerateDocuments=true", "-p:EnableRequestDelegateGenerator=true", "-p:TreatWarningsAsErrors=true"])
    {
        build.ArgumentList.Add(argument);
    }

    using var process = Process.Start(build) ?? throw new InvalidOperationException("Could not start dotnet build.");
    await process.WaitForExitAsync();
    if (process.ExitCode != 0)
    {
        Console.Error.WriteLine($"error: dotnet build exited with {process.ExitCode}.");
        return process.ExitCode;
    }
}

if (!File.Exists(generated))
{
    Console.Error.WriteLine($"error: the build did not generate an OpenAPI document at '{Path.GetRelativePath(root, generated)}'.");
    return 1;
}

var document = Normalize(await File.ReadAllTextAsync(generated));
if (update)
{
    Directory.CreateDirectory(Path.GetDirectoryName(committed)!);
    await File.WriteAllTextAsync(committed, document, new System.Text.UTF8Encoding(false));
    Console.WriteLine($"Updated {Relative}.");
    return 0;
}

var contract = File.Exists(committed) ? Normalize(await File.ReadAllTextAsync(committed)) : null;
if (contract == document)
{
    Console.WriteLine("OpenAPI contract is up to date.");
    return 0;
}

Console.Error.WriteLine($"drift: '{Relative}' differs from the build-time OpenAPI document.");
if (contract is not null) { ReportFirstDifference(contract.Split('\n'), document.Split('\n')); }
Console.Error.WriteLine("Re-run with `dotnet run eng/openapi.cs -- --update` and commit the change.");
return 1;

static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

static void ReportFirstDifference(string[] committed, string[] generated)
{
    var line = 0;
    while (line < committed.Length && line < generated.Length && committed[line] == generated[line]) { line++; }
    var from = Math.Max(0, line - 3);
    Console.Error.WriteLine($"first difference at line {line + 1} (committed {committed.Length} lines, generated {generated.Length}):");
    for (var index = from; index < Math.Min(committed.Length, line + 4); index++) { Console.Error.WriteLine($"- {committed[index]}"); }
    for (var index = from; index < Math.Min(generated.Length, line + 4); index++) { Console.Error.WriteLine($"+ {generated[index]}"); }
}
