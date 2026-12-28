using System.Reflection;

// Starts the server under its former file name, Audorix.ChatX.Api.dll (Phase 153). Nothing else happens here: the
// arguments go in and the exit code comes out unchanged.
var server = Assembly.Load("Audorix.Ruentis.Api");

// ASP.NET Core takes the name of the application from the entry assembly.
Assembly.SetEntryAssembly(server);

var result = server.EntryPoint!.Invoke(null, BindingFlags.DoNotWrapExceptions, null, [args], null);
return result is int exitCode ? exitCode : 0;
