using System.Reflection;
using DbUp;
using DbUp.Engine;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ChristSays.Core.Data;

public static class Migrator
{
    private const string MigrationsFolder = ".Data.Migrations.";

    /// <summary>Runs the SQL scripts in Data/Migrations that haven't run yet, in name order.</summary>
    public static void Run(string connectionString, ILogger logger)
    {
        var upgrader = DeployChanges.To
            .PostgresqlDatabase(connectionString)
            .WithScripts(LoadScripts())
            .WithTransactionPerScript()
            .LogToNowhere()
            .Build();

        var pending = upgrader.GetScriptsToExecute();
        if (pending.Count == 0)
        {
            logger.LogInformation("Database is up to date.");
            return;
        }

        foreach (var s in pending) logger.LogInformation("Running migration {Script}", s.Name);
        var result = upgrader.PerformUpgrade();
        if (!result.Successful)
            throw new InvalidOperationException($"Migration {result.ErrorScript?.Name} failed: {result.Error.Message}", result.Error);
        logger.LogInformation("Ran {Count} migration(s).", pending.Count);

        // A migration can add types (the first one adds citext). Npgsql caches the database's types per
        // connection string, so reload them or reading a new column type fails until the app restarts.
        using var conn = new NpgsqlConnection(connectionString);
        conn.Open();
        conn.ReloadTypes();
    }

    /// <summary>
    /// Scripts are named by file name only (for example "0001_initial_schema.sql"), not by the assembly's
    /// namespace, so renaming the project never makes an old script look new and run a second time.
    /// </summary>
    private static IEnumerable<SqlScript> LoadScripts()
    {
        var assembly = typeof(Migrator).Assembly;
        foreach (var resource in assembly.GetManifestResourceNames()
                     .Where(n => n.Contains(MigrationsFolder) && n.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(n => n, StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream);
            yield return new SqlScript(ShortName(resource), reader.ReadToEnd());
        }
    }

    private static string ShortName(string resourceName) =>
        resourceName[(resourceName.IndexOf(MigrationsFolder, StringComparison.Ordinal) + MigrationsFolder.Length)..];
}
