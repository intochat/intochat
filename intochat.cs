#!/usr/bin/env -S dotnet --
#:project os/IntoChat.OS/IntoChat.OS.csproj
#:property AssemblyName=IntoChat.Launcher
#:property PackageId=IntoChat.Launcher
#:property JsonSerializerIsReflectionEnabledByDefault=true
#:property PublishAot=false
using IntoChat.LocalSetup;

var root = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Directory.GetCurrentDirectory();
return await IntoChatLauncher.RunAsync(root, args);
