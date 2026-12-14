static class ReportEndpoints
{
    public static void MapReportEndpoints(this WebApplication app)
    {
        app.MapPost("/reports", (ReportBuffer buffer) =>
        {
            var job = new ReportJob(Guid.NewGuid());
            return buffer.Writer.TryWrite(job)
                ? Results.Accepted(value: new { reportId = job.Id })
                : Results.Json(new { error = "reports-busy" }, statusCode: 429);
        });
        app.MapGet("/reports/completed", (ReportBuffer buffer) =>
            Results.Ok(new { completed = Volatile.Read(ref buffer.Completed) }));
    }
}
