using AIDA.AgentFramework;
using TimHanewich.Foundry.OpenAI.Responses;
using Newtonsoft.Json.Linq;
using Spectre.Console;

namespace AIDA
{
    public class ShellTool : TextFunction
    {
        private readonly int _timeoutSeconds;

        public ShellTool(int timeoutSeconds)
        {
            _timeoutSeconds = timeoutSeconds;
            Name = "shell";
            Description = "Executes a single shell command on the host machine (Windows/cmd.exe or Linux/bash) and returns the combined standard output and standard error. Use this for file system operations, running compilers, or checking system status.";
            InputParameters.Add(new FunctionInputParameter("command", "The shell command to execute."));
        }

        public override async Task<string> ExecuteAsync(JObject? arguments = null)
        {
            string? cmd = null;
            if (arguments != null)
            {
                JProperty? prop = arguments.Property("command");
                if (prop != null) cmd = prop.Value.ToString();
            }

            if (cmd == null)
            {
                return "You must provide the 'command' parameter! It wasn't provided.";
            }

            string FriendlyTime = DateTime.Now.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture); // e.g. 5:45 AM or 8:32 PM

            AnsiConsole.Markup("[gray][italic]starting at " + FriendlyTime + ": '" + Markup.Escape(cmd) + "'... [/][/]");
            string response = await Tools.ExecuteShellAsync(cmd, _timeoutSeconds);
            AnsiConsole.MarkupLine("[gray][italic]done[/][/]");
            return response;
        }
    }
}
