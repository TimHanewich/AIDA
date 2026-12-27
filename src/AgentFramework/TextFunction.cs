using Newtonsoft.Json.Linq;
using TimHanewich.Foundry.OpenAI.Responses;

namespace AIDA.AgentFramework
{
    public abstract class TextFunction : ExecutableFunction
    {
        public abstract Task<string> ExecuteAsync(JObject? arguments = null);

        public override async Task<FunctionCallOutput> ExecuteOutputAsync(string call_id, JObject? arguments)
        {
            string result = await ExecuteAsync(arguments);
            return new FunctionCallOutput(call_id, result);
        }
    }
}
