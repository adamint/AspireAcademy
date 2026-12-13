internal static class ShippingClient
{
    public static void AddShippingClient(this WebApplicationBuilder builder) =>
        builder.Services.AddHttpClient("shipping", client =>
        {
            client.BaseAddress = new Uri(builder.Configuration["Parameters:shipping-url"]!);
            client.Timeout = TimeSpan.FromSeconds(2);
        });
}
