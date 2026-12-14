using System.Text.Json;
using Microsoft.Extensions.AI;

static class CatalogPrompt
{
    public static ChatMessage[] Create(string question, ulong id, string name) =>
    [
        new(ChatRole.System, "CATALOG REQUEST\n" + JsonSerializer.Serialize(new { question, record = new { id, name } })),
        new(ChatRole.User, question)
    ];
}
