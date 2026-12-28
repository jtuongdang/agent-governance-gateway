using Gateway.Domain;
using MediatR;
namespace Gateway.Application;
public record ExecuteTool(Call Context) : IRequest<Reply>;
public interface IOperations { Task<Reply> Execute(Call c, string tool, string order); }
public class ExecuteHandler(IOperations store) : IRequestHandler<ExecuteTool, Reply>
{
    public Task<Reply> Handle(ExecuteTool req, CancellationToken token)
    {
        var j = req.Context.Body;
        j.Fields("tool_name", "args", "ai_rationale");
        var name = j.Str("tool_name");
        j.Str("ai_rationale", 1000);
        return store.Execute(req.Context, name, Risk.Validate(name, j.GetProperty("args")));
    }
}
