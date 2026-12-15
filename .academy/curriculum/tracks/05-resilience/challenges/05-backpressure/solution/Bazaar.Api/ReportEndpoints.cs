static class ReportEndpoints
{
    public static void MapReportEndpoints(this WebApplication app)
    {
        app.MapPost("/reports", (ReportBuffer buffer, HttpResponse response) =>
        {
            var job = new ReportJob(Guid.NewGuid());
            if (buffer.Writer.TryWrite(job))
            {
                return Results.Accepted(value: new { reportId = job.Id });
            }
            response.Headers.RetryAfter = "2";
            return Results.Json(new { error = "reports-busy" }, statusCode: 429);
        });
        app.MapGet("/reports/completed", (ReportBuffer buffer) =>
            Results.Ok(new { completed = Volatile.Read(ref buffer.Completed) }));
    }
}
