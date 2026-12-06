using Npgsql;

namespace Inventory_Management.Infrastructure.Persistence.Data;

/// <summary>
/// Resolves PostgreSQL connection strings from Npgsql key-value strings or cloud platform DATABASE_URL URIs.
/// </summary>
public static class ConnectionStringResolver
{
    public static string Resolve(string? defaultConnection, string? databaseUrl)
    {
        var raw = !string.IsNullOrWhiteSpace(defaultConnection)
            ? defaultConnection.Trim()
            : databaseUrl?.Trim();

        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new InvalidOperationException(
                "Database connection string is not configured. Set ConnectionStrings__DefaultConnection or DATABASE_URL.");
        }

        if (raw.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            return ConvertPostgresUriToConnectionString(raw);
        }

        return raw;
    }

    private static string ConvertPostgresUriToConnectionString(string uriString)
    {
        if (!Uri.TryCreate(uriString, UriKind.Absolute, out var uri))
        {
            throw new InvalidOperationException("The configured PostgreSQL connection URI is invalid.");
        }

        var database = Uri.UnescapeDataString(uri.AbsolutePath.Trim('/'));
        if (string.IsNullOrWhiteSpace(uri.Host) || string.IsNullOrWhiteSpace(database))
        {
            throw new InvalidOperationException("The configured PostgreSQL URI must include a host and database name.");
        }

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.IsDefaultPort || uri.Port <= 0 ? 5432 : uri.Port,
            Database = database,
            SslMode = SslMode.Prefer,
            Timeout = 60,
            CommandTimeout = 60,
            KeepAlive = 30
        };

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            var userInfo = uri.UserInfo.Split(':', 2);
            builder.Username = Uri.UnescapeDataString(userInfo[0]);
            if (userInfo.Length > 1)
            {
                builder.Password = Uri.UnescapeDataString(userInfo[1]);
            }
        }

        if (!string.IsNullOrEmpty(uri.Query))
        {
            ApplyQueryParameters(builder, uri.Query);
        }

        return builder.ConnectionString;
    }

    private static void ApplyQueryParameters(NpgsqlConnectionStringBuilder builder, string query)
    {
        var pairs = query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
        foreach (var pair in pairs)
        {
            var kv = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(kv[0]);
            var value = kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : string.Empty;

            if (!key.Equals("sslmode", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var normalized = value.Replace("-", string.Empty, StringComparison.Ordinal);
            if (Enum.TryParse<SslMode>(normalized, ignoreCase: true, out var sslMode))
            {
                builder.SslMode = sslMode;
            }
        }
    }
}

