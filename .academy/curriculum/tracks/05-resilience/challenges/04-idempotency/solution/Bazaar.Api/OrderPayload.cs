using Npgsql;

static class OrderPayload
{
    public static bool Matches(NpgsqlDataReader existing, int productId, int quantity) =>
        existing.GetInt32(1) == productId && existing.GetInt32(2) == quantity;
}
