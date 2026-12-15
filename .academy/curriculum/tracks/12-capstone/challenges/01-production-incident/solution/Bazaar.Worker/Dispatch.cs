static class Dispatch
{
    public const string UpdateSql = """
        UPDATE order_status SET processed = true, deliveries = deliveries + 1,
            dispatches = dispatches + CASE WHEN processed THEN 0 ELSE 1 END
        WHERE order_id = $1 AND product_id = $2 AND quantity = $3
        """;
}
