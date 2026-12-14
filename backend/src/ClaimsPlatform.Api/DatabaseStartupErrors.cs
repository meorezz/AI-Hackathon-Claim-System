using System.Net.Sockets;
using Npgsql;

namespace ClaimsPlatform.Api;

/// <summary>
/// Turns a failed first connection to Supabase into one plain message that says what to fix.
/// Never includes the password.
/// </summary>
public static class DatabaseStartupErrors
{
    public static bool IsConnectionFailure(Exception ex) =>
        ex is NpgsqlException || ex.GetBaseException() is NpgsqlException or SocketException;

    public static string Explain(Exception ex, string? connectionString)
    {
        string host = "?", user = "?";
        int port = 0;
        try
        {
            var b = new NpgsqlConnectionStringBuilder(connectionString);
            host = b.Host ?? "?";
            port = b.Port;
            user = b.Username ?? "?";
        }
        catch (ArgumentException) { /* malformed string: fall through with placeholders */ }

        var target = $"Host={host};Port={port};Username={user}";
        var pg = ex as PostgresException ?? ex.GetBaseException() as PostgresException;

        var hint = pg switch
        {
            { MessageText: var m } when m.Contains("tenant/user", StringComparison.OrdinalIgnoreCase)
                                     || m.Contains("Tenant or user not found", StringComparison.OrdinalIgnoreCase) =>
                "The Supabase pooler does not know this project. Either the project is paused or deleted " +
                "(open the Supabase dashboard and restore it), or Host/Username do not match the project. " +
                "Copy the Session pooler string from Supabase > Connect: the region in Host and the " +
                "'postgres.<project-ref>' Username must both be that project's.",
            { SqlState: PostgresErrorCodes.InvalidPassword } =>
                "Wrong database password. Reset it in Supabase > Project Settings > Database, then update " +
                "the ConnectionStrings:Postgres user secret.",
            { SqlState: PostgresErrorCodes.InvalidAuthorizationSpecification } =>
                "The database rejected the user name. Check Username in the connection string.",
            _ when ex.GetBaseException() is SocketException =>
                "Could not reach the database host. Check Host, your network, and that the project is not paused. " +
                "On an IPv4-only network use the Session pooler host (aws-<n>-<region>.pooler.supabase.com), not db.<ref>.supabase.co.",
            _ => "Check ConnectionStrings:Postgres (user secrets or environment) against Supabase > Connect."
        };

        return $"Cannot connect to Postgres ({target}): {ex.GetBaseException().Message}{Environment.NewLine}{hint}";
    }
}
