using Microsoft.Extensions.Configuration;
using Npgsql;

namespace ClaimsPlatform.Infrastructure.Persistence;

/// <summary>
/// Describes where ConnectionStrings:Postgres came from (appsettings, user-secrets, environment...) and whether a
/// real password is set, without ever revealing the password. Used to debug 28P01 "password authentication failed".
/// </summary>
public static class ConnectionStringDiagnostics
{
    private static readonly string[] Placeholders = ["__SET_VIA_USER_SECRETS_OR_ENV__", "YOUR_DB_PASSWORD", "<PASSWORD>"];

    public static (string Summary, bool LooksUnset) Describe(IConfiguration config, string name = "Postgres")
    {
        var key = $"ConnectionStrings:{name}";
        var raw = config[key];
        if (string.IsNullOrWhiteSpace(raw)) return ($"{key} is not set by any configuration source.", true);

        // The last provider that has the key wins, so search from the end.
        var source = "unknown source";
        if (config is IConfigurationRoot root)
            foreach (var p in root.Providers.Reverse())
                if (p.TryGet(key, out _)) { source = p.ToString() ?? p.GetType().Name; break; }

        NpgsqlConnectionStringBuilder b;
        try { b = new NpgsqlConnectionStringBuilder(raw); }
        catch (ArgumentException)
        {
            // Deliberately no exception message: it can echo fragments of the password.
            return ($"{key} (from {source}) could not be parsed. A ';' or quote in the password breaks the connection string.", true);
        }

        var pw = b.Password;
        var unset = string.IsNullOrEmpty(pw) || Placeholders.Any(x => pw.Contains(x, StringComparison.Ordinal));
        var state = string.IsNullOrEmpty(pw) ? "MISSING"
            : unset ? "still the PLACEHOLDER from the sample config"
            : $"set ({pw.Length} characters)";
        return ($"{key} from {source}: Host={b.Host}; Port={b.Port}; Username={b.Username}; Password {state}.", unset);
    }
}
