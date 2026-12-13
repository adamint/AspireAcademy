static class AcademyFixtures
{
    public static void AddAcademyFixtures(this WebApplicationBuilder builder) { }

    public static void MapAcademyFixtures(this WebApplication app)
    {
        if (app.Environment.IsDevelopment() && app.Configuration["Payments:ApiKey"] == "grader-payment-placeholder")
        {
            app.MapPost("/development/payments/blank-key", () =>
            {
                app.Configuration["Payments:ApiKey"] = " ";
                return Results.NoContent();
            });
        }
    }
}
