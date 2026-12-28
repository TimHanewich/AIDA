using AIDA.AgentFramework;
using Newtonsoft.Json.Linq;
using Spectre.Console;
using TimHanewich.Foundry.OpenAI.Responses;

namespace AIDA
{
    public class ViewImage : ExecutableFunction
    {
        public ViewImage()
        {
            Name = "view_image";
            Description = "Load an image into the conversation so you can inspect its visual contents.";
            InputParameters.Add(new FunctionInputParameter("path", "A local image file path or a public HTTP(S) image URL.") { Required = true });
        }

        public override Task<FunctionCallOutput> ExecuteOutputAsync(string call_id, JObject? arguments)
        {
            string? path = arguments?["path"]?.ToString();
            if (string.IsNullOrWhiteSpace(path))
            {
                return ErrorAsync(call_id, "'path' parameter was empty!");
            }

            InputImage image;
            if (File.Exists(path))
            {
                try
                {
                    image = InputImage.FromFile(path);
                    AnsiConsole.Markup("[gray][italic]'" + Path.GetFileName(path) + "'... [/][/]");
                }
                catch (Exception ex)
                {
                    return ErrorAsync(call_id, "Could not load image: " + ex.Message);
                }
            }
            else if (Uri.TryCreate(path, UriKind.Absolute, out Uri? uri) &&
                     (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                image = InputImage.FromURL(path);
                AnsiConsole.Markup("[gray][italic]'" + path + "'... [/][/]");
            }
            else
            {
                return ErrorAsync(call_id, "No image file found at '" + path + "'. Provide an existing file path or an HTTP(S) image URL.");
            }

            FunctionCallOutput output = new FunctionCallOutput();
            output.CallId = call_id;
            output.Output.Add(image);
            AnsiConsole.MarkupLine("[gray][italic]attached[/][/]");
            return Task.FromResult(output);
        }

        private static Task<FunctionCallOutput> ErrorAsync(string call_id, string message)
        {
            AnsiConsole.MarkupLine("[gray][italic]could not attach image[/][/]");
            return Task.FromResult(new FunctionCallOutput(call_id, message));
        }
    }
}
