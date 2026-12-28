using System.Text.Json;
using Gateway.Domain;
namespace Gateway.Application;
public record Completion(JsonElement Message, int Input, int Output, string RequestId);
public interface ILlmProvider
{
    Task<Completion> Chat(Usage usage, JsonElement messages);
}
