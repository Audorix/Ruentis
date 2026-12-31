using System.Globalization;

namespace Audorix.Ruentis.PushGateway;

/// <summary>
/// What Audorix can do about a server, at the command line of the gateway: <c>servers</c> lists them, <c>block</c>,
/// <c>unblock</c> and <c>limit</c> change one. They work while the gateway runs.
/// </summary>
internal static class GatewayCommands
{
    public static bool Known(string[] args) => args.Length > 0 && args[0] is "servers" or "block" or "unblock" or "limit" or "help";

    public static int Run(string[] args, GatewayStore store, TextWriter output)
    {
        if (args is ["servers"])
        {
            foreach (var (server, phones, sent) in store.List())
            {
                var limit = server.PhoneLimit switch { null => "", GatewayStore.Unlimited => ", no phone limit", { } own => $", limit {own} phones" };
                output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"{server.Id:N}  since {server.CreatedAtUtc:yyyy-MM-dd}, last used {(server.LastUsedOn is { } day ? day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "never")}, {phones} phones, {sent} sent today{limit}{(server.Blocked ? ", BLOCKED" : "")}"));
            }

            return 0;
        }

        if (args.Length >= 2 && Guid.TryParse(args[1], out var id))
        {
            bool? done = args switch
            {
                ["block", _] => store.Block(id, true),
                ["unblock", _] => store.Block(id, false),
                ["limit", _, "default"] => store.Limit(id, null),
                ["limit", _, "none"] => store.Limit(id, GatewayStore.Unlimited),
                ["limit", _, var number] when int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var phones) && phones > 0 => store.Limit(id, phones),
                _ => null,
            };
            if (done is { } found)
            {
                output.WriteLine(found ? "Done." : "There is no server with this number.");
                return found ? 0 : 1;
            }
        }

        output.WriteLine("""
            servers                              lists the registered servers
            block <server> | unblock <server>    a blocked server can send nothing
            limit <server> <phones|none|default> phones of one server that get notifications
            Without a command the gateway starts.
            """);
        return args is ["help"] ? 0 : 1;
    }
}
