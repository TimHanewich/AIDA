using System;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using System.Collections.Generic;
using TimHanewich.Foundry;
using TimHanewich.Foundry.OpenAI.Responses;
using TimHanewich.Foundry.OpenAI.Images;

namespace AIDA
{
    public class AIDASettings
    {
        private const int DefaultShellTimeoutSeconds = 30 * 60;
        internal const int MaxShellTimeoutSeconds = 4_294_967; // CancellationTokenSource timer limit in whole seconds
        
        //Text generation settings
        public List<TextModelConfig> TextModelConfigs {get; set;} = new List<TextModelConfig>();
        internal TextModelConfig? ActiveTextModel => TextModelConfigs.FirstOrDefault();
        public Verbosity? VerbosityLevel {get; set;} //the amount of verbosity to use
        public ReasoningEffortLevel? ReasoningEffortLevel {get; set;} //the amount of reasoning effort to use

        //Image generation settings
        public ModelConnectionInfo? ImageModel {get; set;} //The model we have for image generation (i.e. gpt-image-2)
        public ImageQuality ImageQuality {get; set;} //The output image quality
        public int ImageWidth {get; set;}
        public int ImageHeight {get; set;}

        //Formatting settings
        public string AssistantMessageColor { get; set; } //the spectre color all AI responses are in (https://spectreconsole.net/appendix/colors)

        //Tool settings
        public bool WebSearchEnabled {get; set;} //the built-in web search
        public bool ShellEnabled {get; set;} //are shell commands (terminal) enabled
        public int ShellTimeoutSeconds {get; set;}

        public AIDASettings()
        {
            //Default
            ImageModel = null;
            
            //Default settings
            VerbosityLevel = null;
            ReasoningEffortLevel = null;
            AssistantMessageColor = "navyblue";
            WebSearchEnabled = false;
            ShellEnabled = false;
            ShellTimeoutSeconds = DefaultShellTimeoutSeconds;
        }

        

        private static string SavePath
        {
            get
            {
                return Path.Combine(Tools.ConfigDirectoryPath, "settings.json");
            }
        }

        public void Save()
        {
            System.IO.File.WriteAllText(SavePath, JsonConvert.SerializeObject(this, Formatting.Indented));
        }

        internal void RememberTextModel(ModelConnectionInfo model)
        {
            if (string.IsNullOrWhiteSpace(model.FoundryUrl) || string.IsNullOrWhiteSpace(model.ModelName))
            {
                return;
            }

            TextModelConfigs.RemoveAll(config => config.Matches(model));
            TextModelConfigs.Insert(0, TextModelConfig.FromModel(model));
        }

        public static AIDASettings Load()
        {
            if (System.IO.File.Exists(SavePath) == false)
            {
                AIDASettings ToReturn = new AIDASettings();
                ToReturn.Save();
                return ToReturn;
            }
            else
            {
                string content = System.IO.File.ReadAllText(SavePath);
                if (content == "")
                {
                    return new AIDASettings();
                }
                JObject? saved = JsonConvert.DeserializeObject<JObject>(content);
                AIDASettings? ToReturn = saved?.ToObject<AIDASettings>();
                if (saved == null || ToReturn == null)
                {
                    return new AIDASettings();
                }
                if (ToReturn.ShellTimeoutSeconds < 1 || ToReturn.ShellTimeoutSeconds > MaxShellTimeoutSeconds)
                {
                    ToReturn.ShellTimeoutSeconds = DefaultShellTimeoutSeconds;
                }
                ToReturn.TextModelConfigs ??= new List<TextModelConfig>();
                if (!saved.TryGetValue(nameof(TextModelConfigs), StringComparison.OrdinalIgnoreCase, out _))
                {
                    JToken? recent = saved.GetValue("RecentTextModelConfigs", StringComparison.OrdinalIgnoreCase);
                    ToReturn.TextModelConfigs = recent?.ToObject<List<TextModelConfig>>() ?? ToReturn.TextModelConfigs;

                    JToken? active = saved.GetValue("TextModel", StringComparison.OrdinalIgnoreCase);
                    TextModelConfig? previousModel = active?.ToObject<TextModelConfig>();
                    if (previousModel != null)
                    {
                        ToReturn.RememberTextModel(previousModel.ToModel());
                    }
                }
                return ToReturn;
            }
        }
    }
}