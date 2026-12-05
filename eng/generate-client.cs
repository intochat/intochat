#!/usr/bin/env dotnet
// Generates the typed Dart HTTP client from openapi/openapi.json using Microsoft Kiota.
// Usage:
//   dotnet tool install --global Microsoft.OpenApi.Kiota
//   dotnet run eng/generate-client.cs
using System.Diagnostics;

var repoRoot = Directory.GetCurrentDirectory();
var openApiSpec = Path.Combine(repoRoot, "openapi", "openapi.json");
var dartOut = Path.Combine(repoRoot, "ui", "lib", "src", "generated", "api");

if (!File.Exists(openApiSpec))
{
    Console.Error.WriteLine($"OpenAPI spec not found at {openApiSpec}. Run `dotnet run eng/openapi.cs` first.");
    return 1;
}

var psi = new ProcessStartInfo("kiota")
{
    WorkingDirectory = repoRoot,
    UseShellExecute = false,
};
foreach (var arg in new[]
{
    "generate",
    "-l", "dart",
    "-d", openApiSpec,
    "-o", dartOut,
    "--class-name", "IntoChatOsClient",
    "--clean-output",
})
{
    psi.ArgumentList.Add(arg);
}

try
{
    using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start kiota.");
    await proc.WaitForExitAsync();
    return proc.ExitCode;
}
catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException)
{
    Console.Error.WriteLine("Microsoft Kiota CLI ('kiota') not found on PATH.");
    Console.Error.WriteLine("Install it once: dotnet tool install --global Microsoft.OpenApi.Kiota");
    return 1;
}
