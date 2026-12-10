using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ChristSays.Core.Bible;

namespace ChristSays.Core.Jobs;

/// <summary>
/// Loads the Bible text in the background after the API starts, when the database doesn't have it yet.
/// The API answers right away; the daily saying and Ask the Gospels say "still loading" until it's done
/// (usually under a minute). A failed download is tried again, waiting longer each time.
/// </summary>
public sealed class BibleImportJob(IServiceScopeFactory scopes, IOptions<BibleOptions> options, ILogger<BibleImportJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.AutoImport) return;
        var wait = TimeSpan.FromSeconds(30);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var importer = scope.ServiceProvider.GetRequiredService<BibleImporter>();
                if (await importer.IsLoadedAsync(stoppingToken)) return;
                await importer.ImportAsync(stoppingToken);
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Loading the Bible text failed. Trying again in {Wait}.", wait);
            }
            await Task.Delay(wait, stoppingToken).ContinueWith(_ => { }, CancellationToken.None);
            wait = TimeSpan.FromSeconds(Math.Min(wait.TotalSeconds * 2, 3600));
        }
    }
}
