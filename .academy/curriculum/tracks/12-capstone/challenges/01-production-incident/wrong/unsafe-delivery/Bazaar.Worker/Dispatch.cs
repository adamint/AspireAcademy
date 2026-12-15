static class Dispatch
{
    public const string UpdateSql = """
        UPDATE order_status SET processed = true, deliveries = deliveries + 1, dispatches = dispatches + 1
        WHERE order_id = $1 AND product_id = $2 AND quantity = $3
        """;
}
