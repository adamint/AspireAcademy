static class ReportEndpoints
{
    public static void MapReportEndpoints(this WebApplication app)
    {
        app.MapPost("/reports", async (ReportBuffer buffer, CancellationToken ct) =>
        {
            var job = new ReportJob(Guid.NewGuid());
            await buffer.Writer.WriteAsync(job, ct);
            return Results.Accepted(value: new { reportId = job.Id });
        });
        app.MapGet("/reports/completed", (ReportBuffer buffer) =>
            Results.Ok(new { completed = Volatile.Read(ref buffer.Completed) }));
    }
}
