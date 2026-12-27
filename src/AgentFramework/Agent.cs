using Newtonsoft.Json.Linq;
using TimHanewich.Foundry;
using TimHanewich.Foundry.OpenAI.Responses;

namespace AIDA.AgentFramework
{
    public class Agent
    {
        private string? SystemPrompt;
        private string? PreviousResponseID;

        public FoundryResource? FoundryResource {get; set;}
        public string? Model {get; set;}
        public List<ExecutableFunction> Tools {get;} = new List<ExecutableFunction>();
        public int InputTokensConsumed {get; private set;}
        public int OutputTokensConsumed {get; private set;}

        public ReasoningEffortLevel? ReasoningEffortLevel {get; set;}
        public Verbosity? VerbosityLevel {get; set;}
        public bool WebSearchEnabled {get; set;}
        public TimeSpan RateLimitCooloff {get; set;} = TimeSpan.FromSeconds(60);

        public event Action<string>? TextResponseReceived;
        public event Action<string>? WebSearchInvoked;
        public event Action<ExecutableFunction, JObject>? ExecutableFunctionInvoked;
        public event Action? InferenceRequested;
        public event Action<int, int>? InferenceReceived;
        public event Action? RateLimitExceeded;
        public event Action<TimeSpan>? RateLimitCoolingOff;

        public Agent(string system_prompt)
        {
            SystemPrompt = system_prompt;
        }

        public async Task PromptAsync(string prompt, params string[] image_paths)
        {
            if (FoundryResource == null)
            {
                throw new Exception("Must set 'FoundryResource' property.");
            }
            if (Model == null)
            {
                throw new Exception("Must set 'Model' parameter.");
            }

            ResponseRequest rr = new ResponseRequest();
            rr.Model = Model;
            rr.Background = false;
            if (ReasoningEffortLevel.HasValue)
            {
                rr.ReasoningEffort = ReasoningEffortLevel;
            }
            if (VerbosityLevel.HasValue)
            {
                rr.VerbosityLevel = VerbosityLevel;
            }

            // Send the developer message once; later requests continue from the previous response.
            if (SystemPrompt != null)
            {
                rr.Inputs.Add(new Message(Role.developer, SystemPrompt));
                SystemPrompt = null;
            }

            Message userMessage = new Message();
            userMessage.Role = Role.user;
            rr.Inputs.Add(userMessage);
            userMessage.Text = prompt;

            foreach (string image_path in image_paths)
            {
                if (File.Exists(image_path) == false)
                {
                    throw new Exception("Image at path '" + image_path + "' does not exist!");
                }
                userMessage.Images.Add(InputImage.FromFile(image_path));
            }

            foreach (ExecutableFunction tool in Tools)
            {
                Function function = new Function();
                function.Name = tool.Name;
                function.Description = tool.Description;
                foreach (FunctionInputParameter parameter in tool.InputParameters)
                {
                    function.Parameters.Add(parameter);
                }
                rr.Tools.Add(function);
            }

            if (WebSearchEnabled)
            {
                rr.Tools.Add(new WebSearchTool());
            }

            while (true)
            {
                rr.PreviousResponseID = PreviousResponseID;

                Response? response = null;
                while (response == null)
                {
                    InferenceRequested?.Invoke();
                    try
                    {
                        response = await FoundryResource.CreateResponseAsync(rr);
                    }
                    catch (Exception ex) when (ex.Message.Contains("rate_limit_exceeded"))
                    {
                        RateLimitExceeded?.Invoke();
                        RateLimitCoolingOff?.Invoke(RateLimitCooloff);
                        await Task.Delay(RateLimitCooloff);
                    }
                }

                InferenceReceived?.Invoke(response.InputTokensConsumed, response.OutputTokensConsumed);
                InputTokensConsumed += response.InputTokensConsumed;
                OutputTokensConsumed += response.OutputTokensConsumed;

                PreviousResponseID = response.Id;
                rr.Inputs.Clear();

                foreach (Exchange output in response.Outputs)
                {
                    if (output is Message message && message.Text != null)
                    {
                        TextResponseReceived?.Invoke(message.Text);
                    }
                    else if (output is FunctionCall call)
                    {
                        foreach (ExecutableFunction tool in Tools)
                        {
                            if (tool.Name == call.FunctionName)
                            {
                                ExecutableFunctionInvoked?.Invoke(tool, call.Arguments);
                                string result = await tool.ExecuteAsync(call.Arguments);
                                rr.Inputs.Add(new FunctionCallOutput(call.CallId, result));
                            }
                        }
                    }
                    else if (output is WebSearchCallQuery search)
                    {
                        WebSearchInvoked?.Invoke(search.Query);
                    }
                }

                if (rr.Inputs.Count == 0)
                {
                    break;
                }
            }
        }
    }
}
