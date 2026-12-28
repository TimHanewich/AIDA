using AIDA.AgentFramework;
using TimHanewich.Foundry.OpenAI.Responses;
using Newtonsoft.Json.Linq;
using Spectre.Console;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace AIDA
{
    public class ReadFileTool : TextFunction
    {
        public ReadFileTool()
        {
            Name = "read_file";
            Description = "Read a local text file or the converted Markdown from a PDF or Office document. Use range 'all' for the whole file or a 1-based, inclusive line range.";
            InputParameters.Add(new FunctionInputParameter("file_path", "The path to the file on the computer, for example 'C:\\Users\\timh\\Downloads\\notes.txt' or '.\\notes.txt' or 'notes.txt'") { Required = true });
            InputParameters.Add(new FunctionInputParameter("range", "Example how to use: 'all' for the whole file, '5:10' for lines 5 through 10, '5:' for line 5 through the end, or ':10' for the beginning through line 10.") { Required = true });
        }

        public override async Task<string> ExecuteAsync(JObject? arguments = null)
        {
            string file_path = "?";
            if (arguments != null)
            {
                JProperty? prop = arguments.Property("file_path");
                if (prop != null) file_path = prop.Value.ToString();
            }

            AnsiConsole.Markup("[gray][italic]reading '" + Markup.Escape(Path.GetFileName(file_path)) + "'[/][/]");
            try
            {
                (int? startLine, int? endLine) = ParseRange(arguments?["range"]);
                string range = startLine.HasValue || endLine.HasValue ? $"[{startLine}:{endLine}]" : "all";
                AnsiConsole.Markup("[gray][italic]:" + Markup.Escape(range) + "[/][/]");

                string result = await ReadFileAsync(file_path, startLine, endLine);
                AnsiConsole.MarkupLine(" [gray][italic]done[/][/]");
                return result;
            }
            catch (Exception ex)
            {
                AnsiConsole.MarkupLine(" [red][italic]failed[/][/]");
                return "Read attempt failed. Exception message: " + ex.Message;
            }
        }

        private static (int? StartLine, int? EndLine) ParseRange(JToken? value)
        {
            const string formatMessage = "range must be a string such as 'all', '5:10', '5:', or ':10'.";
            if (value == null || value.Type != JTokenType.String)
            {
                throw new ArgumentException(formatMessage);
            }

            string range = value.ToString().Trim();
            if (string.Equals(range, "all", StringComparison.OrdinalIgnoreCase))
            {
                return (null, null);
            }

            string[] bounds = range.Split(':', StringSplitOptions.TrimEntries);
            if (bounds.Length != 2 || (bounds[0].Length == 0 && bounds[1].Length == 0))
            {
                throw new ArgumentException(formatMessage);
            }

            int? startLine = ParseLineNumber(bounds[0]);
            int? endLine = ParseLineNumber(bounds[1]);
            if (startLine > endLine)
            {
                throw new ArgumentException("The first line in range must not be greater than the last line.");
            }
            return (startLine, endLine);
        }

        private static int? ParseLineNumber(string value)
        {
            if (value.Length == 0)
            {
                return null;
            }
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int line) || line < 1)
            {
                throw new ArgumentException("Line numbers in range must be positive integers.");
            }
            return line;
        }

        private static async Task<string> ReadFileAsync(string path, int? startLine, int? endLine)
        {
            if (System.IO.File.Exists(path) == false)
            {
                return "File with path '" + path + "' does not exist!";
            }

            string[] markitdown_extensions = new string[]{".docx", ".pptx", ".xlsx", ".pdf"};
            string[] image_extensions = new string[]{".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".apng", ".gif", ".bmp", ".dib", ".webp", ".avif", ".heic", ".heif", ".tif", ".tiff", ".ico", ".cur", ".jp2", ".j2k", ".jpf", ".jpx", ".jxl", ".tga", ".pcx", ".ppm", ".pgm", ".pbm", ".pnm", ".psd", ".xcf", ".exr", ".hdr", ".dds", ".svg", ".svgz", ".eps", ".ai", ".wmf", ".emf", ".raw", ".cr2", ".cr3", ".crw", ".nef", ".nrw", ".arw", ".srf", ".sr2", ".orf", ".rw2", ".raf", ".dng", ".pef", ".x3f", ".3fr", ".mrw", ".dcr", ".kdc"};

            //DECLARE TO RETURN
            string TORETURN = "";
            bool useRange = startLine.HasValue || endLine.HasValue;
            int firstLine = startLine ?? 1;
            int lastLine = endLine ?? int.MaxValue;

            //Get file type extensions
            string ext = Path.GetExtension(path); //returns like ".txt" for example (with the dot)

            //Do it by markitdown? If not, plain text
            if (markitdown_extensions.Contains(ext))
            {
                //Check if python is installed AND if markitdown is installed with simple test to import!
                string response = await Tools.ExecuteShellAsync("python -c \"import markitdown\"");

                //If it worked, it will return absolutley nothing
                if (response != "")
                {
                    return "Unable to read the file: python and markitdown must be installed for the ability to read files of that extension type. Please instruct the user to install these.";
                }

                //Prepare a temp file to read into
                string file_name = Path.GetFileNameWithoutExtension(path); //Get the file name
                string file_name_temp = file_name + "_temp_" + Guid.NewGuid().ToString().Replace("-", "").Substring(0, 5) + ".md"; //Create a temp file name for reading into.
                string dir_path = Path.GetDirectoryName(path)!;
                string full_temp_path = Path.Combine(dir_path, file_name_temp);

                //Run command and use markitdown to convert and save in that temporary file
                string COMMAND = "python -m markitdown \"" + path + "\" -o \"" + full_temp_path + "\"";
                string RESPONSE = await Tools.ExecuteShellAsync(COMMAND);

                //Handle if it worked as expected...
                if (File.Exists(full_temp_path))
                {
                    string content = System.IO.File.ReadAllText(full_temp_path);
                    if (content != null && content != "")
                    {
                        //It worked!

                        //First delete the temp file
                        System.IO.File.Delete(full_temp_path);

                        //Return it
                        if (useRange)
                        {
                            using StringReader reader = new StringReader(content);
                            TORETURN = ReadLineRange(reader, firstLine, lastLine);
                        }
                        else
                        {
                            TORETURN = content;
                        }
                    }
                    else //didn't work. content was null or blank
                    {
                        //If we got down to here, that means it didn't go as planned. This is the fallback!

                        //If the temp file exists, still delete it (clean up)
                        if (File.Exists(full_temp_path))
                        {
                            File.Delete(full_temp_path);
                        }

                        //Return command results
                        return "Reading of file '" + path + "' was unsuccessfull. Here was the direct output of the attempt to use markitdown to convert it: '" + RESPONSE + "'.";
                    }
                }
            }
            else if (image_extensions.Contains(ext)) //an image?
            {
                TORETURN = "The read_file tool can not be used on an image file.";                
            }
            else if (useRange)
            {
                using StreamReader reader = File.OpenText(path);
                TORETURN = ReadLineRange(reader, firstLine, lastLine);
            }
            else //assume it is plain text related (like .txt or .md for example)
            {
                TORETURN = System.IO.File.ReadAllText(path);
            }

            //Before returning, check maximum
            //max chars = 10,485,760
            //See this error: https://i.imgur.com/8jHB247.png
            if (TORETURN.Length > 10_000_000)
            {
                return "Content of file '" + path + "' was " + TORETURN.Length.ToString("#,##0") + " characters and that is too long to provide back.";
            }
            return TORETURN;

        }

        private static string ReadLineRange(TextReader reader, int firstLine, int lastLine)
        {
            StringBuilder result = new StringBuilder();
            int line = 1;
            int next;
            while ((next = reader.Read()) != -1)
            {
                char character = (char)next;
                bool selected = line >= firstLine;
                if (selected)
                {
                    result.Append(character);
                }
                if (character == '\r' && reader.Peek() == '\n')
                {
                    reader.Read();
                    if (selected)
                    {
                        result.Append('\n');
                    }
                }
                if (character == '\r' || character == '\n')
                {
                    if (line == lastLine)
                    {
                        break;
                    }
                    line++;
                }
            }
            return result.ToString();
        }

        private static string ReadWordDocument(string path)
        {
            string RawXmlContent = "";
            try
            {
                FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read);
                MemoryStream ms = new MemoryStream();
                fs.CopyTo(ms);
                ZipArchive za = new ZipArchive(ms, ZipArchiveMode.Read);
                foreach (ZipArchiveEntry zae in za.Entries)
                {
                    if (zae.FullName == "word/document.xml")
                    {
                        Stream EntryStream = zae.Open();
                        StreamReader sr = new StreamReader(EntryStream);
                        string RawText = sr.ReadToEnd();
                        RawXmlContent = RawText;
                    }
                }
            }
            catch (Exception ex)
            {
                return "There was an error while trying to open word document '" + path + "'. Exception message: " + ex.Message;
            }

            string ToReturn = "";
            if (RawXmlContent == "")
            {
                ToReturn = "Unable to read Word document content.";
            }
            else
            {
                string[] parts = RawXmlContent.Split("<w:t>", StringSplitOptions.None);
                for (int t = 1; t < parts.Length; t++)
                {
                    string ThisPart = parts[t];
                    int ClosingTagLocation = ThisPart.IndexOf("</w:t>");
                    if (ClosingTagLocation > -1)
                    {
                        string TextContent = ThisPart.Substring(0, ClosingTagLocation);
                        ToReturn = ToReturn + TextContent + "\n";
                    }
                }
                ToReturn = ToReturn.TrimEnd('\n');
            }

            return ToReturn;
        }
    }
}
