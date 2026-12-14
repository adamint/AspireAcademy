using Npgsql;

static class AcademyFixtures
{
    private const string FixtureDsn = "Host=127.0.0.1;Port=1;Database=aa_reporting_unavailable;Username=fixture;Timeout=2";

    public static void AddAcademyFixtures(this WebApplicationBuilder builder) { }

    public static void MapAcademyFixtures(this WebApplication app)
    {
        var config = app.Configuration;
        if (!app.Environment.IsDevelopment() || !string.IsNullOrEmpty(config.GetConnectionString("reporting")))
        {
            return;
        }

        const string reportingSetting = "ConnectionStrings:reporting";
        app.MapPost("/development/reporting/unavailable", () =>
        {
            config[reportingSetting] = FixtureDsn;
            return Results.NoContent();
        });

        // Use the fresh grader server, but connect to a different database without writing any data.
        app.MapPost("/development/reporting/use/{database}", (string database) =>
        {
            if (database is not ("postgres" or "template1"))
            {
                return Results.NotFound();
            }

            var dsn = new NpgsqlConnectionStringBuilder(config.GetConnectionString("catalogdb"))
            {
                Database = database
            };
            config[reportingSetting] = dsn.ConnectionString;
            return Results.NoContent();
        });
    }
}
