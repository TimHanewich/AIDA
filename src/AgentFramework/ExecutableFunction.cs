using Newtonsoft.Json.Linq;
using TimHanewich.Foundry.OpenAI.Responses;

namespace AIDA.AgentFramework
{
    public abstract class ExecutableFunction
    {
        public string Name {get; set;} = string.Empty;
        public string Description {get; set;} = string.Empty;
        public List<FunctionInputParameter> InputParameters {get;} = new List<FunctionInputParameter>();

        public abstract Task<string> ExecuteAsync(JObject? arguments = null);
    }
}
