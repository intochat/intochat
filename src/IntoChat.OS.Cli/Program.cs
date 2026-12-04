// The runtime edge CLI. It talks to the kernel's HTTP edge only, never directly to the Orleans cluster:
//   approve|deny <plan id>                                 answer a confirmation as the person at this machine
//   link <server> <code> | link <intochat://...> | status  enroll or inspect IntoChat Cloud device link
//   unlink                                                 leave IntoChat Cloud
//   import-exports --calendar <path> --plaud <path>        import personal exports into local hybrid memory
// Options: --base <url> (default http://localhost:5080) --brain <id> (default owner); each also reads INTOCHAT_<NAME>.
// Proof comes from the environment, never the command line: INTOCHAT_PRESENCE, INTOCHAT_BASIC, or INTOCHAT_SESSION.
return await IntoChat.OS.Cli.CliCommands.Run(args, Console.Out, Console.Error, Environment.GetEnvironmentVariable);
