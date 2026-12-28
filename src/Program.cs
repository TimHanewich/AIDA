using System;
using System.Globalization;
using Newtonsoft.Json.Linq;
using Spectre.Console;
using System.Reflection;
using TimHanewich.Foundry;
using AIDA.AgentFramework;
using TimHanewich.Foundry.OpenAI.Responses;
using TimHanewich.Foundry.OpenAI.Images;
using Newtonsoft.Json;

namespace AIDA
{
    public class Program
    {
        

        //VARIABLES THAT MUST EXIST OUTSIDE OF ONE FUNCTION AND BE ACCESSIBLE BY MULTIPLE FUNCTIONS
        public static List<ConversationTurn> ConversationHistory = new List<ConversationTurn>();          //Full history log of the conversation




        public static void Main(string[] args)
        {
            RunAsync().Wait();
        }

        public static Agent CreateAgent(AIDASettings settings, out List<string> instructionFiles)
        {
            Agent agent = new Agent(Tools.GetSystemPrompt(settings.ShellEnabled, out instructionFiles));
            TextModelConfig? activeModel = settings.ActiveTextModel;
            if (activeModel?.FoundryUrl != null)
            {
                agent.FoundryResource = new FoundryResource(activeModel.FoundryUrl);
                agent.FoundryResource.ApiKey = activeModel.ApiKey;
            }
            agent.Model = activeModel?.ModelName;
            agent.VerbosityLevel = settings.VerbosityLevel;
            agent.ReasoningEffortLevel = settings.ReasoningEffortLevel;

            //Timeout settings
            agent.RateLimitCooloff = TimeSpan.FromSeconds(60);

            //Register tools
            agent.Tools.AddRange(GetTools(settings));
            agent.WebSearchEnabled = settings.WebSearchEnabled;

            //Event handlers
            agent.TextResponseReceived += text => OnTextResponseReceived(text, settings.AssistantMessageColor);
            agent.InferenceRequested += OnInferenceRequested;
            agent.InferenceReceived += OnInferenceReceived;
            agent.ExecutableFunctionInvoked += OnToolInvoked;
            agent.WebSearchInvoked += OnWebSearch;
            agent.RateLimitExceeded += OnRateLimited;
            agent.RateLimitCoolingOff += OnRateLimitCoolingDown;

            return agent;
        }

        private static void OnTextResponseReceived(string text, string color)
        {
            ConversationHistory.Add(new ConversationTurn(true, text));            //Add the AI's response to the ConversationHistory
            PrintAIMessage(text, color);
        }

        private static void OnToolInvoked(ExecutableFunction ef, JObject arguments)
        {
            //AnsiConsole.Markup("[gray][italic]calling '" + ef.Name + "'... [/][/]");
            AnsiConsole.Markup("[bold]" + ef.Name + "[/]: ");
        }

        private static void OnWebSearch(string query)
        {
            AnsiConsole.MarkupLine("[bold]Web Search[/]: [gray]'" + query+ "'...[/] ");
        }

        private static void OnInferenceRequested()
        {
            AnsiConsole.Markup("[gray][italic]thinking... [/][/]");
        }

        private static void OnInferenceReceived(int input_tokens_consumed, int output_tokens_consumed)
        {
            AnsiConsole.MarkupLine("[gray][italic]complete[/][/]");
        }

        private static void OnRateLimited()
        {
            AnsiConsole.MarkupLine("[DarkOrange][italic]Rate Limited by Foundry[/][/]");
        }

        private static void OnRateLimitCoolingDown(TimeSpan cooldown_time)
        {
            AnsiConsole.MarkupLine("[gray][italic]Cooling down for " + cooldown_time.TotalSeconds.ToString("#,##0") + " seconds... [/][/]");
        }

        private static IEnumerable<ExecutableFunction> GetTools(AIDASettings settings)
        {
            yield return new CheckCurrentTimeTool();
            yield return new ReadFileTool();
            yield return new WriteFileTool();
            yield return new EditFileTool();
            yield return new DeleteFileTool();
            yield return new ExploreDirectoryTool();
            yield return new CreateDirectoryTool();
            yield return new DeleteDirectoryTool();
            yield return new WebFetchTool();
            yield return new ViewImage();
            yield return new GenerateImageTool(settings);
            yield return new EditImageTool(settings);
            yield return new WaitTool();
            yield return new CalculateTool();

            if (settings.ShellEnabled)
            {
                yield return new ShellTool(settings.ShellTimeoutSeconds);
            }
        }

        private static async Task RefreshAgentAccessTokenAsync(Agent agent, ModelConnectionInfo? model)
        {
            if (agent.FoundryResource == null || model == null || model.ApiKey != null ||
                model.TenantID == null || model.ClientID == null || model.ClientSecret == null)
            {
                return;
            }

            if (model.AuthenticatedTokenCredentials == null || model.AuthenticatedTokenCredentials.Expires < DateTime.UtcNow)
            {
                await Tools.FoundryAuthAsync(model);
                Console.WriteLine();
            }
            agent.FoundryResource.AccessToken = model.AuthenticatedTokenCredentials?.AccessToken;
        }

        public static async Task RunAsync()
        {

            #region "Setup"

            //Ensure ConsoleOutput is in UTF-8 so it can show bullet points
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            //Does config directory exist? if not, make it
            if (System.IO.Directory.Exists(Tools.ConfigDirectoryPath) == false)
            {
                System.IO.Directory.CreateDirectory(Tools.ConfigDirectoryPath);
            }

            //Wait for the first chat message to load saved settings and create the agent.
            AIDASettings settings = new AIDASettings();
            Agent? agent = null;
            ModelConnectionInfo? textModel = null;

            #endregion

            //Add welcoming message
            string opening_msg = "Hi, I'm AIDA, and I'm here to help! What can I do for you?";
            AnsiConsole.MarkupLine("[bold][" + settings.AssistantMessageColor + "]" + opening_msg + "[/][/]");

            //Add link to project
            AnsiConsole.MarkupLine("[gray][italic]github.com/TimHanewich/AIDA[/][/]");

            //Version just below
            Assembly ass = Assembly.GetExecutingAssembly();
            Version? v = ass.GetName().Version;
            if (v != null)
            {
                AnsiConsole.MarkupLine("[gray][italic]AIDA version " + v.ToString().Substring(0, v.ToString().Length - 2) + "[/][/]");
            }

            //Infinite chat
            Console.WriteLine();
            List<string> ImagePathsToIncludeOnNextMessage = new List<string>();            //List of images loaded "in the chamber" and ready to go into next prompt
            while (true)
            {
            //Collect input
            Input:

                //Collect the raw input
                string? input = null;
                while (input == null)
                {
                    Console.Write("> ");
                    input = Console.ReadLine();
                    Console.WriteLine();
                }

                string? command = null;
                string argument = "";
                if (input.StartsWith('/'))
                {
                    string[] parts = input[1..].Split((char[]?)null, 2, StringSplitOptions.TrimEntries);
                    command = parts[0];
                    argument = parts.Length == 2 ? parts[1] : "";
                }

                if (string.Equals(command, "help", StringComparison.OrdinalIgnoreCase))
                {
                    AnsiConsole.MarkupLine("Here are the commands you can use:");
                    Console.WriteLine();
                    AnsiConsole.MarkupLine("[bold]/clear[/] - clear the chat history.");
                    AnsiConsole.MarkupLine("[bold]/settings[/] - Open AIDA's settings menu");
                    AnsiConsole.MarkupLine("[bold]/tools[/] - list all tools AIDA has available to it.");
                    AnsiConsole.MarkupLine("[bold]/stats[/] - view usage statistics.");
                    AnsiConsole.MarkupLine("[bold]/export[/] - export the conversation as Markdown to Downloads with an automatically generated filename.");
                    AnsiConsole.MarkupLine("[bold]/export filename.md[/] - export with a custom filename (no spaces); .md is added if omitted. Example: /export my_chat");
                    Console.WriteLine();
                    goto Input;
                }
                else if (string.Equals(command, "settings", StringComparison.OrdinalIgnoreCase))
                {
                    SettingsMenu();
                    Console.WriteLine();
                    goto Input;
                }
                else if (string.Equals(command, "tools", StringComparison.OrdinalIgnoreCase))
                {
                    AnsiConsole.MarkupLine("[underline]AIDA's Available Tools[/]");
                    if (agent == null)
                    {
                        AnsiConsole.MarkupLine("[gray]Showing default tools until conversation settings load.[/]");
                    }
                    foreach (ExecutableFunction ef in agent?.Tools ?? GetTools(settings))
                    {
                        AnsiConsole.MarkupLine("[bold][blue]" + ef.Name + "[/][/] - [gray]" + ef.Description + "[/]");
                    }
                    Console.WriteLine();
                    goto Input;
                }
                else if (string.Equals(command, "clear", StringComparison.OrdinalIgnoreCase))
                {
                    agent = null;
                    textModel = null;
                    settings = new AIDASettings();
                    ConversationHistory.Clear();                          //clear out conversation history
                    ImagePathsToIncludeOnNextMessage.Clear();             //clear out all images that were added and awaiting to be sent in
                    AnsiConsole.MarkupLine("[blue][bold]Chat history cleared. Images in waiting cleared. Settings and prompt files will reload on your next message.[/][/]");
                    Console.WriteLine();
                    goto Input;
                }
                else if (string.Equals(command, "stats", StringComparison.OrdinalIgnoreCase))
                {
                    Stats s = Stats.Load();
                    s.PrintReport();
                    goto Input;
                }
                else if (string.Equals(command, "image", StringComparison.OrdinalIgnoreCase))
                {
                    string path = argument;

                    //Strip out the leading and trailing quotes if necessary
                    if (path.StartsWith("\""))
                    {
                        path = path.Substring(1);
                    }
                    if (path.EndsWith("\""))
                    {
                        path = path.Substring(0, path.Length-1);
                    }

                    List<string> ImagePathsToAnalyze = new List<string>();

                    //Get list of images to examine
                    if (Directory.Exists(path)) //if a folder
                    {
                        string[] files = Directory.GetFiles(path);
                        ImagePathsToAnalyze.AddRange(files);
                    }
                    else if (File.Exists(path)) //if a single image
                    {
                        ImagePathsToAnalyze.Add(path);
                    }
                    else
                    {
                        AnsiConsole.MarkupLine("[red]No file at path '" + Markup.Escape(path) + "'.[/]");
                        Console.WriteLine();
                        AnsiConsole.MarkupLine("[red]Example usage:[/]");
                        AnsiConsole.MarkupLine("[red]\t/image C:\\Users\\timh\\Downloads\\my_image.jpg    //provide a single image[/]");
                        AnsiConsole.MarkupLine("[red]\t/image C:\\Users\\timh\\Downloads\\my_images\\      //provide multiple images in a folder[/]");
                        Console.WriteLine();
                        goto Input;
                    }

                    //Filter to only ones that are acceptable images
                    List<string> ConfirmedImages = new List<string>();
                    string[] image_extensions = new string[]{".png", ".jpg", ".jpeg"};
                    foreach (string PathToAnalyze in ImagePathsToAnalyze)
                    {
                        string extension = Path.GetExtension(PathToAnalyze).ToLower();
                        if (image_extensions.Contains(extension))
                        {
                            ConfirmedImages.Add(PathToAnalyze);
                        }
                    }

                    //If there aren't any legit images, say that and fail
                    if (ConfirmedImages.Count == 0)
                    {
                        AnsiConsole.MarkupLine("[red]No acceptable image types in the provided path.[/]");
                        Console.WriteLine();
                        goto Input;
                    }

                    //Add them to include on next message
                    foreach (string ConfirmedImage in ConfirmedImages)
                    {
                        ImagePathsToIncludeOnNextMessage.Add(ConfirmedImage);
                        AnsiConsole.MarkupLine("[gray][italic]Image '" + Markup.Escape(ConfirmedImage) + "' added[/][/]");
                    }

                    //Go back to input
                    Console.WriteLine();
                    goto Input;
                }
                else if (string.Equals(command, "export", StringComparison.OrdinalIgnoreCase))
                {
                    //Set up default name: DEFAULT is Downloads folder
                    string name = "aida_export_" + Guid.NewGuid().ToString().Replace("-", "").Substring(0, 5) + ".md";
                    
                    //Did they specify a specific name?
                    if (argument.Length > 0 && !argument.Any(char.IsWhiteSpace))
                    {
                        name = argument;
                    }

                    //Ensure the name has a ".md" at the end, just in case the user did not provide it
                    if (name.ToLower().EndsWith(".md") == false)
                    {
                        name = name + ".md";
                    }

                    //Turn the name into a full path in the downloads folder.
                    string DownloadsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                    string path = Path.Combine(DownloadsDir, name);

                    //Pack it all
                    string FULL = "# Export of AIDA Conversation at " + DateTimeOffset.Now.ToString() + "\n\n";
                    foreach (ConversationTurn ct in ConversationHistory)
                    {
                        FULL = FULL + ct.AsMarkdown() + "\n\n";
                    }

                    //Export it
                    System.IO.File.WriteAllText(path, FULL.Trim());

                    //Confirm!
                    AnsiConsole.MarkupLine("[green]Exported to '" + Markup.Escape(path) + "'![/]");

                    //Go back to input
                    Console.WriteLine();
                    goto Input;
                }
                else if (command != null)
                {
                    AnsiConsole.MarkupLine("[red]Command not recognized: /" + Markup.Escape(command) + ".[/] Type [bold]/help[/] for available commands.");
                    Console.WriteLine();
                    goto Input;
                }

                bool firstMessage = agent == null;
                List<string>? instructionFiles = null;
                if (agent == null)
                {
                    settings = AIDASettings.Load();
                    textModel = settings.ActiveTextModel?.ToModel();
                    if (textModel == null)
                    {
                        AnsiConsole.MarkupLine("[red]You did not provide connection info for a text generation model (Responses API). Please run /settings to do so.[/]");
                        Console.WriteLine();
                        goto Input;
                    }
                    agent = CreateAgent(settings, out instructionFiles);
                }

                await RefreshAgentAccessTokenAsync(agent, textModel);

                if (firstMessage && !string.IsNullOrWhiteSpace(agent.Model))
                {
                    AnsiConsole.MarkupLine("[gray][italic]Conversation settings set. Model: " + Markup.Escape(agent.Model) + "[/][/]");
                }
                if (instructionFiles != null && instructionFiles.Count > 0)
                {
                    AnsiConsole.MarkupLine("[gray][italic]Loaded working directory instructions: " + Markup.Escape(string.Join(", ", instructionFiles)) + "[/][/]");
                }

                //Track tokens before calling for stats later
                int prevInput = agent.InputTokensConsumed;
                int prevOutput = agent.OutputTokensConsumed;

                //Add the prompt that will be sent in to the conversation history just to track it for potential later export.
                ConversationTurn UserInput = new ConversationTurn(false, input);
                ConversationHistory.Add(UserInput);

                //Prompt (trigger loop)
                try
                {
                    //Send in the prompt to the responses API!
                    await agent.PromptAsync(input, ImagePathsToIncludeOnNextMessage.ToArray());
                    
                    //Important: immediately clear this out as they were just provided and done with now! Wouldn't want these to be provided over and over again the next messages.
                    ImagePathsToIncludeOnNextMessage.Clear(); 
                    
                    //new line after to break from everything
                    Console.WriteLine(); 
                }
                catch (Exception ex)
                {
                    Console.WriteLine();
                    AnsiConsole.MarkupLine("[red]Uh oh! There was an issue when prompting the underlying model. Message: " + Markup.Escape(ex.Message) + "[/]");
                    Console.WriteLine();
                    Console.WriteLine();
                    AnsiConsole.Markup("[italic][gray]Press enter to try another input... [/][/]");
                    Console.ReadLine();
                }
                
                //Log consumption (even on failure, tokens may have been consumed)
                int deltaInput = agent.InputTokensConsumed - prevInput;
                int deltaOutput = agent.OutputTokensConsumed - prevOutput;
                if (deltaInput > 0 || deltaOutput > 0)
                {
                    //Create consumption event
                    ConsumptionEvent ce = new ConsumptionEvent();
                    ce.Model = agent.Model;                         //record model
                    ce.InputTokens = deltaInput;                    //record input tokens
                    ce.OutputTokens = deltaOutput;                  //record output tokens

                    //Save
                    Stats s = Stats.Load();
                    s.AddConsumptionEvent(ce);
                    s.Save();
                }

            } //END INFINITE CHAT

        }



        #region "UTILITIES"

        public static string MarkdownToSpectre(string markdown)
        {

            string ToReturn = markdown;

            //First, look for bolds (**)
            int OnIndex = 0;
            while (true)
            {
                int DoubleStarLocation1 = ToReturn.IndexOf("**", OnIndex);
                if (DoubleStarLocation1 != -1)
                {
                    int DoubleStarLocation2 = ToReturn.IndexOf("**", DoubleStarLocation1 + 2);
                    if (DoubleStarLocation2 != -1)
                    {
                        //Replace first "**" with "[bold]"
                        string PartBefore = ToReturn.Substring(0, DoubleStarLocation1);
                        string PartAfter = ToReturn.Substring(DoubleStarLocation1 + 2);
                        ToReturn = PartBefore + "[bold]" + PartAfter;

                        //Find second "**" again
                        DoubleStarLocation2 = ToReturn.IndexOf("**", DoubleStarLocation1);
                        PartBefore = ToReturn.Substring(0, DoubleStarLocation2);
                        PartAfter = ToReturn.Substring(DoubleStarLocation2 + 2);
                        ToReturn = PartBefore + "[/]" + PartAfter;

                        //Update OnIndex
                        OnIndex = DoubleStarLocation2;
                    }
                    else
                    {
                        break;
                    }
                }
                else
                {
                    break;
                }
            }

            //Look for italics "*"
            OnIndex = 0;
            while (true)
            {
                int StarLocation1 = ToReturn.IndexOf("*", OnIndex);
                if (StarLocation1 != -1)
                {
                    int StarLocation2 = ToReturn.IndexOf("*", StarLocation1 + 1);
                    if (StarLocation2 != -1)
                    {
                        //Replace first star with "[italic]"
                        string PartBefore = ToReturn.Substring(0, StarLocation1);
                        string PartAfter = ToReturn.Substring(StarLocation1 + 1);
                        ToReturn = PartBefore + "[italic]" + PartAfter;

                        //Find second "*" again and replace with "[/]"
                        StarLocation2 = ToReturn.IndexOf("*", StarLocation1);
                        PartBefore = ToReturn.Substring(0, StarLocation2);
                        PartAfter = ToReturn.Substring(StarLocation2 + 1);
                        ToReturn = PartBefore + "[/]" + PartAfter;


                        //Update OnIndex
                        OnIndex = StarLocation2;
                    }
                    else
                    {
                        break;
                    }
                }
                else
                {
                    break;
                }
            }

            //Headings
            string[] lines = ToReturn.Split("\n", StringSplitOptions.None);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.StartsWith("# ") || line.StartsWith("## ") || line.StartsWith("### ") || line.StartsWith("#### "))
                {
                    int SpaceLocation = line.IndexOf(" ");
                    if (SpaceLocation != -1)
                    {
                        string ReplacementLine = "[underline]" + line.Substring(SpaceLocation + 1) + "[/]";
                        lines[i] = ReplacementLine;
                    }
                }
            }
            //Now re-stitch together
            ToReturn = "";
            foreach (string line in lines)
            {
                ToReturn = ToReturn + line + "\n";
            }
            if (ToReturn.Length > 0)
            {
                ToReturn = ToReturn.Substring(0, ToReturn.Length - 1); //remove last one we added
            }

            //bullet points
            lines = ToReturn.Split("\n", StringSplitOptions.None);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith("- "))
                {
                    lines[i] = "• " + lines[i].Substring(2);
                }
                else if (lines[i].StartsWith("  - ")) //sub bullet
                {
                    lines[i] = "  ‣ " + lines[i].Substring(4);
                }
            }
            //Now re-stitch together
            ToReturn = "";
            foreach (string line in lines)
            {
                ToReturn = ToReturn + line + "\n";
            }
            if (ToReturn.Length > 0)
            {
                ToReturn = ToReturn.Substring(0, ToReturn.Length - 1); //remove last one we added
            }


            return ToReturn;
        }

        public static void PrintAIMessage(string message, string color = "navyblue")
        {
            //Convert the markdown it gave to spectre and AnsiConsole it out
            string ToDisplay = message;
            ToDisplay = Markup.Escape(ToDisplay); //Make it save to have []

            //Print
            try
            {
                string SpectreFormat = MarkdownToSpectre(ToDisplay);
                Console.WriteLine();
                AnsiConsole.MarkupLine("[" + color + "]" + SpectreFormat + "[/]");
            }
            catch (Exception ex)
            {
                AnsiConsole.MarkupLine("[yellow]There was an error while displaying the response with formatting. Displaying it below normally instead.[/]");
                Console.WriteLine();
                AnsiConsole.MarkupLine("[yellow]Error message: " + Markup.Escape(ex.Message) + "[/]");
                Console.WriteLine();
                Console.WriteLine(message);
            }
        }

        public static void SettingsMenu()
        {
            //LOAD SETTINGS TO USE AND UPDATE HERE
            AIDASettings SettingsToModify = AIDASettings.Load();

            //Loop until selected out
            while (true)
            {

                //Print header
                Console.WriteLine();
                AnsiConsole.MarkupLine("[bold][underline]AIDA SETTINGS MENU[/][/]");

                //AIDA version
                Assembly ass = Assembly.GetExecutingAssembly();
                Version? v = ass.GetName().Version;
                if (v != null)
                {
                    AnsiConsole.MarkupLine("AIDA version [bold]" + v.ToString().Substring(0, v.ToString().Length - 2) + "[/]");
                }

                //Config directory
                AnsiConsole.MarkupLine("Config directory: [bold]" + Tools.ConfigDirectoryPath + "[/]");

                //Ask what to do
                Console.WriteLine();
                SelectionPrompt<string> SettingToDo = new SelectionPrompt<string>();
                SettingToDo.Title("What do you want to do?");
                SettingToDo.AddChoice("Update Text Model");
                SettingToDo.AddChoice("Update Image Model");
                SettingToDo.AddChoice("Change Assistant Message Color");
                SettingToDo.AddChoice("Enable/Disable Tools");
                SettingToDo.AddChoice("Change Shell Command Timeout");
                SettingToDo.AddChoice("Save & Continue");
                string SettingToDoAnswer = AnsiConsole.Prompt(SettingToDo);

                //Handle what to do
                if (SettingToDoAnswer == "Update Text Model")
                {
                    //Show current text model info
                    Console.WriteLine();
                    TextModelConfig? activeModel = SettingsToModify.ActiveTextModel;
                    if (activeModel != null)
                    {
                        AnsiConsole.MarkupLine("[bold]Foundry Resource:[/] [blue]" + Markup.Escape(activeModel.FoundryUrl) + "[/]");

                        if (activeModel.ApiKey != null)
                        {
                            AnsiConsole.MarkupLine("[bold]Auth Type:[/] [blue]API Key[/]");
                        }
                        else if (activeModel.TenantID != null && activeModel.ClientID != null && activeModel.ClientSecret != null)
                        {
                            AnsiConsole.MarkupLine("[bold]Auth Type:[/] [blue]Access Token[/]");
                        }
                        else
                        {
                            AnsiConsole.MarkupLine("[bold]Auth Type:[/] [blue](unknown)[/]");
                        }

                        string modelName = activeModel.ModelName != null ? Markup.Escape(activeModel.ModelName) : "(none)";
                        string verbosityText = SettingsToModify.VerbosityLevel != null ? SettingsToModify.VerbosityLevel.Value.ToString().ToLower() : "(unselected)";
                        string reasoningText = SettingsToModify.ReasoningEffortLevel != null ? SettingsToModify.ReasoningEffortLevel.Value.ToString().ToLower() : "(unselected)";
                        AnsiConsole.MarkupLine("[bold]Model:[/] [blue]" + modelName + "[/]");
                        AnsiConsole.MarkupLine("[bold]Verbosity:[/] [blue]" + verbosityText + "[/]");
                        AnsiConsole.MarkupLine("[bold]Reasoning:[/] [blue]" + reasoningText + "[/]");
                    }
                    else
                    {
                        AnsiConsole.MarkupLine("[bold]Text Model:[/] [blue]none[/]");
                    }
                    Console.WriteLine();

                    if (AnsiConsole.Confirm("Do you want to update the text model?", false))
                    {
                        ModelConnectionInfo textModel = SelectTextModel(SettingsToModify);
                        SettingsToModify.RememberTextModel(textModel);

                        //Verbosity
                        SelectionPrompt<Verbosity> verbosityPrompt = new SelectionPrompt<Verbosity>();
                        verbosityPrompt.Title("What verbosity level do you want?");
                        verbosityPrompt.AddChoices(Enum.GetValues<Verbosity>());
                        SettingsToModify.VerbosityLevel = AnsiConsole.Prompt(verbosityPrompt);

                        //Reasoning
                        SelectionPrompt<ReasoningEffortLevel> reasoningPrompt = new SelectionPrompt<ReasoningEffortLevel>();
                        reasoningPrompt.Title("What level of reasoning effort do you want?");
                        reasoningPrompt.AddChoices(Enum.GetValues<ReasoningEffortLevel>());
                        SettingsToModify.ReasoningEffortLevel = AnsiConsole.Prompt(reasoningPrompt);
                    }
                }
                else if (SettingToDoAnswer == "Update Image Model")
                {
                    //Show current image model info
                    Console.WriteLine();
                    if (SettingsToModify.ImageModel != null)
                    {
                        AnsiConsole.MarkupLine("[bold]Foundry Resource:[/] [blue]" + Markup.Escape(SettingsToModify.ImageModel.FoundryUrl) + "[/]");

                        if (SettingsToModify.ImageModel.ApiKey != null)
                        {
                            AnsiConsole.MarkupLine("[bold]Auth Type:[/] [blue]API Key[/]");
                        }
                        else if (SettingsToModify.ImageModel.TenantID != null && SettingsToModify.ImageModel.ClientID != null && SettingsToModify.ImageModel.ClientSecret != null)
                        {
                            AnsiConsole.MarkupLine("[bold]Auth Type:[/] [blue]Access Token[/]");
                        }
                        else
                        {
                            AnsiConsole.MarkupLine("[bold]Auth Type:[/] [blue](unknown)[/]");
                        }

                        string modelName = SettingsToModify.ImageModel.ModelName != null ? Markup.Escape(SettingsToModify.ImageModel.ModelName) : "(none)";
                        string qualityText = SettingsToModify.ImageQuality.ToString().ToLower();
                        string widthText = SettingsToModify.ImageWidth > 0 ? SettingsToModify.ImageWidth.ToString() + "px" : "(unselected)";
                        string heightText = SettingsToModify.ImageHeight > 0 ? SettingsToModify.ImageHeight.ToString() + "px" : "(unselected)";
                        AnsiConsole.MarkupLine("[bold]Model:[/] [blue]" + modelName + "[/]");
                        AnsiConsole.MarkupLine("[bold]Quality:[/] [blue]" + qualityText + "[/]");
                        AnsiConsole.MarkupLine("[bold]Width:[/] [blue]" + widthText + "[/]");
                        AnsiConsole.MarkupLine("[bold]Height:[/] [blue]" + heightText + "[/]");
                    }
                    else
                    {
                        AnsiConsole.MarkupLine("[bold]Image Model:[/] [blue]none[/]");
                    }
                    Console.WriteLine();

                    if (AnsiConsole.Confirm("Do you want to update the image model?", false))
                    {
                        SettingsToModify.ImageModel = Tools.CollectModelConnectionInfo(SettingsToModify.ImageModel);

                        //Image quality
                        SelectionPrompt<ImageQuality> qualityPrompt = new SelectionPrompt<ImageQuality>();
                        qualityPrompt.Title("What image quality do you want?");
                        qualityPrompt.AddChoices(Enum.GetValues<ImageQuality>());
                        SettingsToModify.ImageQuality = AnsiConsole.Prompt(qualityPrompt);

                        //Image width
                        TextPrompt<int> widthPrompt = new TextPrompt<int>("Image width (px)?");
                        if (SettingsToModify.ImageWidth > 0)
                        {
                            widthPrompt.DefaultValue(SettingsToModify.ImageWidth);
                        }
                        SettingsToModify.ImageWidth = AnsiConsole.Prompt(widthPrompt);

                        //Image height
                        TextPrompt<int> heightPrompt = new TextPrompt<int>("Image height (px)?");
                        if (SettingsToModify.ImageHeight > 0)
                        {
                            heightPrompt.DefaultValue(SettingsToModify.ImageHeight);
                        }
                        SettingsToModify.ImageHeight = AnsiConsole.Prompt(heightPrompt);
                    }
                }
                else if (SettingToDoAnswer == "Change Assistant Message Color")
                {
                    AnsiConsole.MarkupLine("Visit here to see the available colors: [bold]https://spectreconsole.net/appendix/colors[/]");
                    string NewColor = AnsiConsole.Ask<string>("New color?");
                    try
                    {
                        AnsiConsole.MarkupLine("Future AI messages will be in [" + NewColor + "]this color[/]");
                        SettingsToModify.AssistantMessageColor = NewColor;
                    }
                    catch
                    {
                        AnsiConsole.MarkupLine("[red]That didn't work! Make sure it is a valid color and try again.[/]");
                    }
                    AnsiConsole.Markup("[gray][italic]enter to continue... [/][/]");
                    Console.ReadLine();
                }
                else if (SettingToDoAnswer == "Enable/Disable Tools")
                {

                    //Prepare packages question (multi selection prompt)
                    MultiSelectionPrompt<string> PackagesQuestion = new MultiSelectionPrompt<string>();
                    PackagesQuestion.Title("What tools do you want enabled?");
                    PackagesQuestion.NotRequired(); //selecting none is fine!
                    PackagesQuestion.AddChoice("Web Search (built in)");
                    PackagesQuestion.AddChoice("Shell");

                    //Defaults
                    if (SettingsToModify.WebSearchEnabled)
                    {
                        PackagesQuestion.Select("Web Search (built in)");
                    }
                    if (SettingsToModify.ShellEnabled)
                    {
                        PackagesQuestion.Select("Shell");
                    }

                    //Ask
                    List<string> PackagesToEnable = AnsiConsole.Prompt(PackagesQuestion);

                    //Enable/Disable: Web Search
                    if (PackagesToEnable.Contains("Web Search (built in)"))
                    {
                        SettingsToModify.WebSearchEnabled = true;
                    }
                    else
                    {
                        SettingsToModify.WebSearchEnabled = false;
                    }

                    //Enable/Disable: Shell
                    SettingsToModify.ShellEnabled = PackagesToEnable.Contains("Shell");

                    //Confirm
                    AnsiConsole.MarkupLine("[green][bold]" + PackagesToEnable.Count.ToString() + " packages enabled[/][/]");
                }
                else if (SettingToDoAnswer == "Change Shell Command Timeout")
                {
                    TextPrompt<string> timeoutPrompt = new TextPrompt<string>("Shell command timeout (HH:MM:SS)?");
                    timeoutPrompt.DefaultValue(FormatShellTimeout(SettingsToModify.ShellTimeoutSeconds));
                    timeoutPrompt.Validate(value => TryParseShellTimeout(value, out _)
                        ? ValidationResult.Success()
                        : ValidationResult.Error("Enter a timeout in HH:MM:SS from 00:00:01 to " + FormatShellTimeout(AIDASettings.MaxShellTimeoutSeconds) + "."));
                    string timeout = AnsiConsole.Prompt(timeoutPrompt);
                    if (TryParseShellTimeout(timeout, out int seconds))
                    {
                        SettingsToModify.ShellTimeoutSeconds = seconds;
                    }
                    AnsiConsole.MarkupLine("[gray]This takes effect in new conversations after saving. Use /clear to start one.[/]");
                }
                else if (SettingToDoAnswer == "Save & Continue")
                {
                    AnsiConsole.Markup("[gray]Saving settings... [/]");
                    SettingsToModify.Save();
                    AnsiConsole.MarkupLine("[green]saved![/]");
                    return; //break out of while loop!
                }
                else
                {
                    AnsiConsole.MarkupLine("[red]Sorry, I can't handle that yet![/]");
                    Console.ReadLine();
                }
            }
        }

        private static ModelConnectionInfo SelectTextModel(AIDASettings settings)
        {
            List<TextModelConfig> recent = settings.TextModelConfigs;
            if (recent.Count == 0)
            {
                return Tools.CollectModelConnectionInfo();
            }

            Table table = new Table();
            table.Title("Recent Text Model Configurations");
            table.AddColumn("#");
            table.AddColumn("Foundry resource");
            table.AddColumn("Model");
            for (int i = 0; i < recent.Count; i++)
            {
                table.AddRow((i + 1).ToString(), Markup.Escape(recent[i].GetResourceName()), Markup.Escape(recent[i].ModelName));
            }
            AnsiConsole.Write(table);

            SelectionPrompt<string> action = new SelectionPrompt<string>();
            action.Title("How do you want to configure the text model?");
            action.AddChoice("Choose a recent configuration");
            action.AddChoice("Enter a new configuration");
            if (AnsiConsole.Prompt(action) == "Enter a new configuration")
            {
                return Tools.CollectModelConnectionInfo(settings.ActiveTextModel?.ToModel());
            }

            TextPrompt<int> numberPrompt = new TextPrompt<int>("Enter the configuration number from the table:");
            numberPrompt.ValidationErrorMessage("Enter a whole number from 1 to " + recent.Count + ".");
            numberPrompt.Validate(number => number >= 1 && number <= recent.Count);
            int selectedNumber = AnsiConsole.Prompt(numberPrompt);
            return recent[selectedNumber - 1].ToModel();
        }

        private static string FormatShellTimeout(int seconds)
        {
            TimeSpan timeout = TimeSpan.FromSeconds(seconds);
            return FormattableString.Invariant($"{(int)timeout.TotalHours:D2}:{timeout.Minutes:D2}:{timeout.Seconds:D2}");
        }

        private static bool TryParseShellTimeout(string value, out int seconds)
        {
            seconds = 0;
            string[] parts = value.Split(':');
            if (parts.Length != 3 || parts[0].Length < 2 || parts[1].Length != 2 || parts[2].Length != 2 ||
                !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int hours) ||
                !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int minutes) ||
                !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int secondPart) ||
                minutes >= 60 || secondPart >= 60)
            {
                return false;
            }

            long totalSeconds = hours * 3600L + minutes * 60 + secondPart;
            if (totalSeconds < 1 || totalSeconds > AIDASettings.MaxShellTimeoutSeconds)
            {
                return false;
            }

            seconds = (int)totalSeconds;
            return true;
        }

        #endregion

    }
}