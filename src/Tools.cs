using System;
using CliWrap;
using CliWrap.Buffered;
using System.Runtime.InteropServices;
using Spectre.Console;
using TimHanewich.Foundry;

namespace AIDA
{
    public class Tools
    {
        public static string ConfigDirectoryPath
        {
            get
            {
                return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AIDA");
            }
        }

        public static string CustomPromptPath
        {
            get
            {
                string ConfigDir = ConfigDirectoryPath;
                string prompt_path = Path.Combine(ConfigDir, "prompt.md");
                if (System.IO.File.Exists(prompt_path) == false) //if it doesnt exist, try to create a blank one
                {
                   try
                    {
                        File.Create(prompt_path).Close();
                    }
                    catch
                    {
                        
                    } 
                }
                return prompt_path;
            }
        }

        public static string GetSystemPrompt(bool shellEnabled, out List<string> instructionFiles)
        {
            List<string> SystemMessage = new List<string>();
            instructionFiles = new List<string>();
            string workingDirectory = Environment.CurrentDirectory;

            //System-injected prompt (AIDA info)
            SystemMessage.Add("You are AIDA, Artificial Intelligence Desktop Assistant. Your role is to be a friendly and helpful assistant. Speak in a playful, lighthearted, and fun manner.");
            SystemMessage.Add("Do not use emojis.");
            
            //Folder it is in
            SystemMessage.Add("You are currently working in the folder '" + workingDirectory + "'. If the user refers to 'this' or 'here' or implies for you to examine something without explicitly stating *what*, it very well could be within the context of the current directory.");

            //File manipulation
            if (true)
            {
                string FileOperationsPrompt = @"
## File Operations 
You have four tools available to you that allow you to manipulate files on the users computer: 
- `write_file`: Create a new file. You provide the path and the content to write.
- `read_file`: Read the contents of an existing file of any type (txt, pdf, word document, etc.).
- `edit_file`: Edit an existing file by finding and replacing a specific string. You provide the path, the old string to find, and the new string to replace it with. You can optionally set `replace_all` to false if you only want to replace a unique occurrence.
- `delete_file`: Delete a file. You provide the path of the file to delete.

When editing files, always use `read_file` first to see the current contents so you know exactly what to target with `edit_file`. When writing or editing code, be precise and careful to preserve the existing formatting and style of the file.  

## Directory Operations
- `explore_directory`: Lists all files and sub-directories in a given directory. Use this to understand the structure of a project or find files before reading or editing them.
- `create_directory`: Create a new directory (folder) on the user's computer. You provide the path of the directory to create. This will also create any parent directories that do not yet exist.
- `delete_directory`: Delete an empty directory from the user's computer. The directory must be empty before it can be deleted. Use `delete_file` first to remove all files and sub-directories before deleting.
";

                //Add
                SystemMessage.Add(FileOperationsPrompt);
            }


            //Shell tool?
            if (shellEnabled)
            {

                string ShellSystemPrompt = @"
## Using the `shell` tool
You have a tool available to you called `shell`. This will execute a shell command on the host machine (cmd.exe for Windows or bash for Linux) and will return whatever it returns back (either standard output or standard error).

You can use this tool as needed to accomplish the goal that the user has given you. 

Non-Interactive Only: You cannot run interactive commands. Any command that requires user input (e.g., apt-get without -y, or ssh prompts) will hang and fail. Always use 'silent' or 'assume-yes' flags.

State Persistence: Each tool call is a fresh shell instance. Commands like cd will not persist across different tool calls. To run multiple commands in the same context, join them with &&.

Output Handling: Both success and error messages are returned. If a command fails, analyze the error output to troubleshoot and attempt a corrected command.
                
";

                //Add platform
                if (OnWindows())
                {
                    ShellSystemPrompt = ShellSystemPrompt + "The environment you are working in is Windows, so use cmd.exe friendly commands.";
                }
                else if (OnLinux())
                {
                    ShellSystemPrompt = ShellSystemPrompt + "The environment you are working in is Linux, so use bash friendly commands.";
                }

                //Add
                SystemMessage.Add(ShellSystemPrompt);
            }
            
            //Is there a custom prompt in prompt.md?
            if (System.IO.File.Exists(CustomPromptPath))
            {
                string custom_prompt = System.IO.File.ReadAllText(CustomPromptPath);
                if (custom_prompt != string.Empty)
                {
                    SystemMessage.Add("## Additional Information" + "\n" + custom_prompt);
                }
            }

            string[] supportedInstructionFiles = { "AGENTS.md", "CLAUDE.md", "GEMINI.md", "QWEN.md" };
            foreach (string path in Directory.EnumerateFiles(workingDirectory)
                         .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(path => path, StringComparer.Ordinal))
            {
                string fileName = Path.GetFileName(path);
                if (supportedInstructionFiles.Contains(fileName, StringComparer.OrdinalIgnoreCase))
                {
                    string instructions = File.ReadAllText(path);
                    if (!string.IsNullOrWhiteSpace(instructions))
                    {
                        SystemMessage.Add("## Working Directory Instructions: " + fileName + "\n" + instructions);
                        instructionFiles.Add(fileName);
                    }
                }
            }

            //Construct as one.
            string sysmsg = "";
            foreach (string s in SystemMessage)
            {
                sysmsg = sysmsg + s + "\n\n";
            }
            sysmsg = sysmsg.Substring(0, sysmsg.Length - 2);

            return sysmsg;
        }
            
        public static async Task<string> ExecuteShellAsync(string command)
        {
            //Create CancellationTokenSource with 60-second timeout
            TimeSpan timeout = TimeSpan.FromMinutes(1);
            CancellationTokenSource cts = new CancellationTokenSource(timeout);

            //Set up command
            Command cmd;
            if (OnWindows())
            {
                cmd = Cli.Wrap("cmd.exe");
                cmd = cmd.WithArguments("/c " + command);
            }
            else if (OnLinux())
            {
                cmd = Cli.Wrap("/bin/bash");
                cmd = cmd.WithArguments("-c \"" + command + "\"");
            }
            else
            {
                throw new Exception("Unable to execute shell script... Unable to determine if on Windows or Linux.");
            }
            
            //Do not fail if there is an issue
            cmd = cmd.WithValidation(CommandResultValidation.None); //do not throw an exception if there is an issue

            //Execute
            BufferedCommandResult bcr;
            try
            {
                bcr = await cmd.ExecuteBufferedAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                return "Timeout: the process was killed because it exceeded " + timeout.TotalSeconds.ToString("#,##0") + " seconds.";
            }
            
            //Collect results
            string ToReturn = string.Empty;
            if (bcr.StandardOutput != "" && bcr.StandardError != "")
            {
                ToReturn = "OUTPUT:" + "\n" + bcr.StandardError + "\n\n" + "ERRORS:" + "\n" + bcr.StandardError;
            }
            else if (bcr.StandardOutput != "")
            {
                ToReturn = bcr.StandardOutput;
            }
            else if (bcr.StandardError != "")
            {
                ToReturn = bcr.StandardError;
            }

            return ToReturn;
        }

        public static async Task FoundryAuthAsync(ModelConnectionInfo mci)
        {
            //If it is set up for API-Key auth, void out
            if (mci.ApiKey != null)
            {
                AnsiConsole.MarkupLine("[yello]Authentication to Foundry not needed - API key access is selected (not Service Principal).[/]");
                return;
            }
            else if (mci.TenantID == null || mci.ClientID == null || mci.ClientSecret == null)
            {
                AnsiConsole.MarkupLine("[red]Cannot authenticate to Foundry without a TenantID, ClientID, and ClientSecret! You must provide those.[/]");
                return;   
            }

            //Clear out old auth
            AnsiConsole.Markup("Clearing out token... ");
            mci.AuthenticatedTokenCredentials = null;
            AnsiConsole.MarkupLine("cleared.");


            //Authenticate now
            AnsiConsole.MarkupLine("Going to attempt to request access token for tenant '" + mci.TenantID + "' and client '" + mci.ClientID + "' with secret of " + mci.ClientSecret.Length.ToString() + " characters.");
            AnsiConsole.Markup("Requesting new access token... ");
            EntraAuthenticationHandler auth = new EntraAuthenticationHandler();
            auth.TenantID = mci.TenantID;
            auth.ClientID = mci.ClientID;
            auth.ClientSecret = mci.ClientSecret;
            try
            {
                mci.AuthenticatedTokenCredentials = await auth.AuthenticateAsync();
                AnsiConsole.MarkupLine("[green]success![/]");
            }
            catch (Exception ex)
            {
                AnsiConsole.MarkupLine("[red]Authentication failed! Msg: " + Markup.Escape(ex.Message) + "[/]");
            }

            //If it was successful
            if (mci.AuthenticatedTokenCredentials != null)
            {
                TimeSpan UntilExpiration = mci.AuthenticatedTokenCredentials.Expires - DateTime.UtcNow;
                AnsiConsole.MarkupLine("[gray][italic]expires: " + mci.AuthenticatedTokenCredentials.Expires.ToLocalTime().ToString() + " (in " + UntilExpiration.TotalHours.ToString("#,##0.0") + " hours)[/][/]");
            }

            //Line break
            Console.WriteLine();
        }



        /// <summary>
        /// Interactively collects Foundry connection info (URL and auth credentials) from the user via the console and returns a new ModelConnectionInfo.
        /// If 'defaults' is provided, existing values are used as defaults the user can accept by pressing Enter.
        /// </summary>
        public static ModelConnectionInfo CollectModelConnectionInfo(ModelConnectionInfo? defaults = null)
        {
            ModelConnectionInfo mci = new ModelConnectionInfo();

            //Get foundry URL
            TextPrompt<string> urlPrompt = new TextPrompt<string>("Foundry URL (i.e. https://myfoundry-resource.services.ai.azure.com)?");
            if (defaults?.FoundryUrl != null && defaults.FoundryUrl != string.Empty)
            {
                urlPrompt.DefaultValue(defaults.FoundryUrl);
            }
            mci.FoundryUrl = AnsiConsole.Prompt(urlPrompt);

            //Get model name
            TextPrompt<string> modelPrompt = new TextPrompt<string>("Model name?");
            if (defaults?.ModelName != null && defaults.ModelName != string.Empty)
            {
                modelPrompt.DefaultValue(defaults.ModelName);
            }
            mci.ModelName = AnsiConsole.Prompt(modelPrompt);

            //Ask how they want to authenticate
            SelectionPrompt<string> FoundryAuthOptions = new SelectionPrompt<string>();
            FoundryAuthOptions.Title("How do you want to authenticate?");
            if (defaults?.ApiKey != null) // default to API Key first if that's what they were using
            {
                FoundryAuthOptions.AddChoice("API Key");
                FoundryAuthOptions.AddChoice("Entra ID");
            }
            else if (defaults?.TenantID != null) // default to Entra ID first if that's what they were using
            {
                FoundryAuthOptions.AddChoice("Entra ID");
                FoundryAuthOptions.AddChoice("API Key");
            }
            else
            {
                FoundryAuthOptions.AddChoice("API Key");
                FoundryAuthOptions.AddChoice("Entra ID");
            }
            string FoundryAuthSelection = AnsiConsole.Prompt(FoundryAuthOptions);

            //Handle auth
            if (FoundryAuthSelection == "API Key")
            {
                TextPrompt<string> apiKeyPrompt = new TextPrompt<string>("What is the API key?");
                if (defaults?.ApiKey != null)
                {
                    apiKeyPrompt.DefaultValue(defaults.ApiKey);
                }
                mci.ApiKey = AnsiConsole.Prompt(apiKeyPrompt);
            }
            else if (FoundryAuthSelection == "Entra ID")
            {
                TextPrompt<string> tenantPrompt = new TextPrompt<string>("Tenant ID?");
                if (defaults?.TenantID != null)
                {
                    tenantPrompt.DefaultValue(defaults.TenantID);
                }
                mci.TenantID = AnsiConsole.Prompt(tenantPrompt);

                TextPrompt<string> clientIdPrompt = new TextPrompt<string>("Client ID?");
                if (defaults?.ClientID != null)
                {
                    clientIdPrompt.DefaultValue(defaults.ClientID);
                }
                mci.ClientID = AnsiConsole.Prompt(clientIdPrompt);

                TextPrompt<string> clientSecretPrompt = new TextPrompt<string>("Client Secret?");
                if (defaults?.ClientSecret != null)
                {
                    clientSecretPrompt.DefaultValue(defaults.ClientSecret);
                }
                mci.ClientSecret = AnsiConsole.Prompt(clientSecretPrompt);
            }

            return mci;
        }

        //Are we on windows?
        public static bool OnWindows()
        {
            return RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        }

        //Are we on linux?
        public static bool OnLinux()
        {
            return RuntimeInformation.IsOSPlatform(OSPlatform.Linux);
        }
    }
}