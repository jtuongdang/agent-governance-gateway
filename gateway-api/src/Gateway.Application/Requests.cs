using System.Text.Json;
using Gateway.Domain;
using MediatR;
namespace Gateway.Application;
public record Call(Actor Who, Guid Trace, Guid Key, JsonElement Body, long? Version = null);
public record CreateTrace(Actor Who) : IRequest<Reply>;
public interface ITraceStore { Task<Reply> Create(Actor who); }
public class CreateTraceHandler(ITraceStore store) : IRequestHandler<CreateTrace, Reply>
{
    public Task<Reply> Handle(CreateTrace request, CancellationToken token) => store.Create(request.Who);
}
