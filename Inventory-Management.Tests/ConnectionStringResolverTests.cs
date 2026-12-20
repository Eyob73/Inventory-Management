using Inventory_Management.Infrastructure.Persistence.Data;
using Npgsql;

namespace Inventory_Management.Tests;

public class ConnectionStringResolverTests
{
    [Fact]
    public void Resolve_UsesDefaultConnection_WhenProvided()
    {
        var defaultConn = "Host=localhost;Port=5432;Database=inv;Username=postgres;Password=secret";

        var resolved = ConnectionStringResolver.Resolve(defaultConn, "postgresql://other:pw@remote:5432/otherdb");

        Assert.Equal(defaultConn, resolved);
    }

    [Fact]
    public void Resolve_ConvertsPostgresqlUri_FromDatabaseUrl()
    {
        var databaseUrl = "postgresql://admin_user:p%40ss%3Aword@internal-db.aletcloud.local:54394/inventory_db";

        var resolved = ConnectionStringResolver.Resolve(null, databaseUrl);
        var builder = new NpgsqlConnectionStringBuilder(resolved);

        Assert.Equal("internal-db.aletcloud.local", builder.Host);
        Assert.Equal(54394, builder.Port);
        Assert.Equal("inventory_db", builder.Database);
        Assert.Equal("admin_user", builder.Username);
        Assert.Equal("p@ss:word", builder.Password);
        Assert.Equal(SslMode.Prefer, builder.SslMode);
        Assert.Equal(60, builder.Timeout);
        Assert.Equal(60, builder.CommandTimeout);
        Assert.Equal(30, builder.KeepAlive);
    }

    [Fact]
    public void Resolve_ConvertsPostgresSchemeWithoutPort_DefaultsTo5432()
    {
        var databaseUrl = "postgres://user:pass+123@db.internal/appdb?sslmode=require";

        var resolved = ConnectionStringResolver.Resolve("", databaseUrl);
        var builder = new NpgsqlConnectionStringBuilder(resolved);

        Assert.Equal("db.internal", builder.Host);
        Assert.Equal(5432, builder.Port);
        Assert.Equal("appdb", builder.Database);
        Assert.Equal("user", builder.Username);
        Assert.Equal("pass+123", builder.Password);
        Assert.Equal(SslMode.Require, builder.SslMode);
    }

    [Fact]
    public void Resolve_RespectsVerifyFullSslMode()
    {
        var databaseUrl = "postgresql://user:pass@db.internal:5432/appdb?sslmode=verify-full";

        var resolved = ConnectionStringResolver.Resolve(null, databaseUrl);
        var builder = new NpgsqlConnectionStringBuilder(resolved);

        Assert.Equal(SslMode.VerifyFull, builder.SslMode);
    }

    [Fact]
    public void Resolve_ThrowsInvalidOperationException_WhenBothMissing()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => ConnectionStringResolver.Resolve(null, "   "));
        Assert.Contains("ConnectionStrings__DefaultConnection", ex.Message);
        Assert.Contains("DATABASE_URL", ex.Message);
    }

    [Fact]
    public void Resolve_ThrowsInvalidOperationException_WhenUriMissingDatabaseName()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ConnectionStringResolver.Resolve(null, "postgresql://user:supersecret@db.internal:5432/"));

        Assert.DoesNotContain("supersecret", ex.Message);
    }

    [Fact]
    public void EnsurePoolBounds_AppliesDefaults_WhenPoolKeywordsMissing()
    {
        var raw = "Host=localhost;Port=5432;Database=inv;Username=postgres;Password=secret";

        var bounded = ConnectionStringResolver.EnsurePoolBounds(raw);
        var builder = new NpgsqlConnectionStringBuilder(bounded);

        Assert.Equal(ConnectionStringResolver.DefaultMaxPoolSize, builder.MaxPoolSize);
        Assert.Equal(ConnectionStringResolver.DefaultConnectionIdleLifetimeSeconds, builder.ConnectionIdleLifetime);
    }

    [Fact]
    public void EnsurePoolBounds_PreservesExplicitMaxPoolSize()
    {
        var raw = "Host=localhost;Port=5432;Database=inv;Username=postgres;Password=secret;Maximum Pool Size=40;Connection Idle Lifetime=120";

        var bounded = ConnectionStringResolver.EnsurePoolBounds(raw);
        var builder = new NpgsqlConnectionStringBuilder(bounded);

        Assert.Equal(40, builder.MaxPoolSize);
        Assert.Equal(120, builder.ConnectionIdleLifetime);
    }

    [Fact]
    public void Resolve_ParsesMaxPoolSizeQueryParameter_FromDatabaseUrl()
    {
        var databaseUrl = "postgresql://user:pass@db.internal:5432/appdb?maxpoolsize=8";

        var resolved = ConnectionStringResolver.Resolve(null, databaseUrl);
        var builder = new NpgsqlConnectionStringBuilder(resolved);

        Assert.Equal(8, builder.MaxPoolSize);
    }
}

