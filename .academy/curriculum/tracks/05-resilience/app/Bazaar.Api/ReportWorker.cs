sealed class ReportWorker(ReportBuffer buffer) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var job in buffer.Reader.ReadAllAsync(stoppingToken))
        {
            Interlocked.Increment(ref buffer.Started);
            // Simulate a fixed amount of work without another dependency or container.
            await Task.Delay(TimeSpan.FromMilliseconds(1500), stoppingToken);
            Interlocked.Increment(ref buffer.Completed);
        }
    }
}
