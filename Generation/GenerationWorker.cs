using Microsoft.Extensions.Options;

namespace rewise.Generation;

// Runs GenerationProcessor in a loop while the API is up; waits PollIntervalSeconds when the queue is empty.
// One instance is a local-phase assumption: F-01 replaces this hosted service with a Container Apps Job entry point.
public sealed class GenerationWorker(
    GenerationProcessor processor, IOptions<GenerationOptions> options, ILogger<GenerationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(options.Value.PollIntervalSeconds);

        while (!stoppingToken.IsCancellationRequested)
        {
            bool found;
            try
            {
                found = await processor.ProcessNextAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Stopping mid-job leaves the article Generating; the lease hands it to the next run.
                break;
            }
            catch (Exception ex)
            {
                // One failing job (e.g. the database is down) must not stop the loop.
                logger.LogError(ex, "Generation job failed unexpectedly");
                found = false;
            }

            if (!found)
            {
                try
                {
                    await Task.Delay(interval, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }
}
