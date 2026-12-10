using System.Data;
using Npgsql;
using Microsoft.Extensions.Configuration;

namespace ChristSays.Core.Data;

public sealed class Db(IConfiguration config)
{
    private readonly string _connectionString = config.GetConnectionString("ChristSays")
        ?? throw new InvalidOperationException("Set ConnectionStrings__ChristSays.");

    public string ConnectionString => _connectionString;

    public async Task<NpgsqlConnection> OpenAsync(CancellationToken ct = default)
    {
        var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync(ct);
        return conn;
    }
}

public static class DbExtensions
{
    /// <summary>Comma list, read in SQL with string_to_array(@ids, ',')::int[].</summary>
    public static string ToCsv(this IEnumerable<int> ids) => string.Join(',', ids);
}
