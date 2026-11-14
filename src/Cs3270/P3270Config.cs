using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cs3270
{
    /// <summary>
    /// A communication configuration, built from optional explicit values and an optional configuration file.
    /// Values read from the file override the explicit ones.
    /// </summary>
    /// <remarks>
    /// The configuration file has one <c>parameter = value</c> per line; lines starting with <c>#</c> are comments.
    /// Recognised parameters: <c>hostname</c>, <c>port</c>, <c>model</c>, <c>traceFile</c>, <c>LUName</c>,
    /// <c>codePage</c>, <c>screensDir</c>, <c>verifyCert</c> and <c>enableTLS</c>.
    /// Values are kept as strings so that invalid values can be reported; check <see cref="IsValid"/>.
    /// </remarks>
    public sealed class P3270Config
    {
#if NET
        internal static readonly Encoding Latin1 = Encoding.Latin1;
#else
        internal static readonly Encoding Latin1 = Encoding.GetEncoding("iso-8859-1");
#endif

        /// <summary>The terminal models accepted by <c>model</c>.</summary>
        public static IReadOnlyList<string> ValidModels { get; } = new[]
        {
            "3278-2", "3278-3", "3278-4", "3278-5",
            "3279-2", "3279-3", "3279-4", "3279-5",
        };

        /// <summary>Single-byte host code pages known to s3270, with their aliases.</summary>
        public static IReadOnlyDictionary<string, string> SbcsCodePages { get; } = new Dictionary<string, string>
        {
            ["cp037"] = "(cp37, us, us-intl)",
            ["cp273"] = "(german)",
            ["cp275"] = "(brazilian)",
            ["cp277"] = "(norwegian)",
            ["cp278"] = "(finnish)",
            ["cp280"] = "(italian)",
            ["cp284"] = "(spanish)",
            ["cp285"] = "(uk)",
            ["cp297"] = "(french)",
            ["cp424"] = "(hebrew)",
            ["cp500"] = "(belgian)",
            ["cp803"] = "(hebrew-old)",
            ["cp870"] = "(polish, slovenian)",
            ["cp871"] = "(icelandic)",
            ["cp875"] = "(greek)",
            ["cp880"] = "(russian)",
            ["cp930"] = "(cp290, japanese-290, japanese-kana)",
            ["cp935"] = "(cp836, simplified-chinese)",
            ["cp937"] = "(traditional-chinese)",
            ["cp939"] = "(cp1027, japanese-1027, japanese-latin)",
            ["cp1026"] = "(turkish)",
            ["cp1047"] = "",
            ["cp1140"] = "(us-euro)",
            ["cp1141"] = "(german-euro)",
            ["cp1142"] = "(norwegian-euro)",
            ["cp1143"] = "(finnish-euro)",
            ["cp1144"] = "(italian-euro)",
            ["cp1145"] = "(spanish-euro)",
            ["cp1146"] = "(uk-euro)",
            ["cp1147"] = "(french-euro)",
            ["cp1148"] = "(belgian-euro)",
            ["cp1149"] = "(icelandic-euro)",
            ["cp1160"] = "(thai)",
            ["cp1388"] = "(chinese-gb18030)",
            ["apl"] = "",
            ["bracket"] = "(oldibm, bracket437)",
        };

        /// <summary>Double-byte host code pages known to s3270, with their aliases.</summary>
        public static IReadOnlyDictionary<string, string> DbcsCodePages { get; } = new Dictionary<string, string>
        {
            ["cp930"] = "(cp1027, cp290, japanese-1027, japanese-290, japanese-kana, japanese-latin)",
            ["cp935"] = "(cp936, simplified-chinese)",
            ["cp937"] = "(traditional-chinese)",
            ["cp1388"] = "(chinese-gb18030)",
        };

        /// <summary>
        /// The local encoding used to talk to s3270 for a given host code page.
        /// Code pages not listed here use ISO-8859-1.
        /// </summary>
        public static IReadOnlyDictionary<string, string> EncodingLookup { get; } = new Dictionary<string, string>
        {
            ["cp037"] = "iso-8859-1",
            ["cp273"] = "iso-8859-1",
            ["cp275"] = "iso-8859-1",
            ["cp277"] = "iso-8859-1",
            ["cp278"] = "iso-8859-1",
            ["cp280"] = "iso-8859-1",
            ["cp284"] = "iso-8859-1",
            ["cp285"] = "iso-8859-1",
            ["cp297"] = "iso-8859-1",
            ["cp424"] = "iso-8859-8",  // hebrew
            ["cp500"] = "iso-8859-1",
            ["cp870"] = "iso-8859-2",  // polish, slovenian
            ["cp871"] = "iso-8859-1",
            ["cp875"] = "iso-8859-7",  // greek
            ["cp880"] = "koi8-r",      // russian
            ["cp1026"] = "iso-8859-9", // turkish
            ["cp1047"] = "iso-8859-1",
            ["cp1140"] = "iso-8859-15",
            ["cp1141"] = "iso-8859-15",
            ["cp1142"] = "iso-8859-15",
            ["cp1143"] = "iso-8859-15",
            ["cp1144"] = "iso-8859-15",
            ["cp1145"] = "iso-8859-15",
            ["cp1146"] = "iso-8859-15",
            ["cp1147"] = "iso-8859-15",
            ["cp1148"] = "iso-8859-15",
        };

        private static readonly Regex HostPattern = new Regex("^ *hostname *=", RegexOptions.CultureInvariant);
        private static readonly Regex PortPattern = new Regex("^ *port *=", RegexOptions.CultureInvariant);
        private static readonly Regex ModelPattern = new Regex("^ *model *=", RegexOptions.CultureInvariant);
        private static readonly Regex TraceFilePattern = new Regex("^ *traceFile *=", RegexOptions.CultureInvariant);
        private static readonly Regex LuPattern = new Regex("^ *LUName *=", RegexOptions.CultureInvariant);
        private static readonly Regex CpPattern = new Regex("^ *codePage *=", RegexOptions.CultureInvariant);
        private static readonly Regex ScreensPattern = new Regex("^ *screensDir *=", RegexOptions.CultureInvariant);
        private static readonly Regex VerifyCertPattern = new Regex("^ *verifyCert *=", RegexOptions.CultureInvariant);
        private static readonly Regex EnableTlsPattern = new Regex("^ *enableTLS *=", RegexOptions.CultureInvariant);

        private readonly ILogger _logger;
        private readonly List<string> _invalidAttributes = new List<string>();

        /// <summary>
        /// Builds a configuration. If <paramref name="cfgFile"/> is given, it is read and overrides the other values.
        /// </summary>
        /// <exception cref="FileNotFoundException">The configuration file does not exist.</exception>
        public P3270Config(string? cfgFile = null, string? hostName = "localhost", string? hostPort = "23",
            string? modelName = "3279-2", string? traceFile = null, string? luName = null,
            string? codePage = "cp037", string? screensDir = null, string? verifyCert = "yes",
            string? enableTLS = "no", ILogger? logger = null)
        {
            _logger = logger ?? NullLogger.Instance;
            CfgFile = cfgFile;
            HostName = hostName;
            HostPort = hostPort;
            ModelName = modelName;
            TraceFile = traceFile;
            LuName = luName;
            CodePage = codePage;
            ScreensDir = screensDir;
            VerifyCert = verifyCert;
            EnableTLS = enableTLS;

            if (!string.IsNullOrEmpty(CfgFile))
            {
                ReadConfig();
            }

            ValidateAttributes();
            IsValid = _invalidAttributes.Count == 0;
            foreach (var attr in _invalidAttributes)
            {
                LogInvalidAttribute(attr);
            }
        }

        /// <summary>The configuration file that was read, if any.</summary>
        public string? CfgFile { get; }

        /// <summary>Host name or IP address.</summary>
        public string? HostName { get; private set; }

        /// <summary>Host port (1..65535).</summary>
        public string? HostPort { get; private set; }

        /// <summary>Terminal model, one of <see cref="ValidModels"/>.</summary>
        public string? ModelName { get; private set; }

        /// <summary>File communication traces are written to; no tracing if not set.</summary>
        public string? TraceFile { get; private set; }

        /// <summary>LU name to connect with; none if not set.</summary>
        public string? LuName { get; private set; }

        /// <summary>Host EBCDIC code page.</summary>
        public string? CodePage { get; private set; }

        /// <summary>Directory screens are saved to by <see cref="P3270Client.SaveScreen"/>.</summary>
        public string? ScreensDir { get; private set; }

        /// <summary><c>"yes"</c> or <c>"no"</c>: verify the host certificate.</summary>
        public string? VerifyCert { get; private set; }

        /// <summary><c>"yes"</c> or <c>"no"</c>: connect with TLS.</summary>
        public string? EnableTLS { get; private set; }

        /// <summary>The encoding used to talk to s3270, derived from <see cref="CodePage"/>.</summary>
        public Encoding Encoding { get; private set; } = Latin1;

        /// <summary>The names of the attributes that failed validation.</summary>
        public IReadOnlyList<string> InvalidAttributes => _invalidAttributes;

        /// <summary>Whether every attribute is valid.</summary>
        public bool IsValid { get; }

        /// <summary>The host port as a number, or <c>null</c> if it is not a valid number.</summary>
        public int? HostPortNumber => TryParsePort(HostPort, out var port) ? port : (int?)null;

        private void ReadConfig()
        {
            foreach (var rawLine in File.ReadLines(CfgFile!))
            {
                var line = rawLine.Replace("\n", "").Replace("\r", "").Replace("\t", "");
                if (HostPattern.IsMatch(line)) HostName = ValueOf(line);
                else if (PortPattern.IsMatch(line)) HostPort = ValueOf(line);
                else if (ModelPattern.IsMatch(line)) ModelName = ValueOf(line);
                else if (TraceFilePattern.IsMatch(line)) TraceFile = ValueOf(line);
                else if (LuPattern.IsMatch(line)) LuName = ValueOf(line);
                else if (CpPattern.IsMatch(line)) CodePage = ValueOf(line);
                else if (ScreensPattern.IsMatch(line)) ScreensDir = ValueOf(line);
                else if (VerifyCertPattern.IsMatch(line)) VerifyCert = ValueOf(line).ToLowerInvariant();
                else if (EnableTlsPattern.IsMatch(line)) EnableTLS = ValueOf(line).ToLowerInvariant();
            }
        }

        private static string ValueOf(string line) => line.Substring(line.IndexOf('=') + 1).Trim();

        private void ValidateAttributes()
        {
            if (ModelName == null || !ValidModels.Contains(ModelName))
            {
                _invalidAttributes.Add("modelName");
            }

            if (!TryParsePort(HostPort, out var port) || port < 1 || port > 65535)
            {
                _invalidAttributes.Add("hostPort");
            }

            if (!string.IsNullOrEmpty(CodePage))
            {
                if (!DbcsCodePages.ContainsKey(CodePage!) && !SbcsCodePages.ContainsKey(CodePage!))
                {
                    _invalidAttributes.Add("codePage");
                }
                else
                {
                    Encoding = GetEncodingForCodePage(CodePage!);
                }
            }

            if (!string.IsNullOrEmpty(ScreensDir) && !Directory.Exists(ScreensDir))
            {
                _invalidAttributes.Add("screensDir");
            }

            if (!string.IsNullOrEmpty(VerifyCert) && VerifyCert != "yes" && VerifyCert != "no")
            {
                _invalidAttributes.Add("verifyCert");
            }

            if (!string.IsNullOrEmpty(EnableTLS) && EnableTLS != "yes" && EnableTLS != "no")
            {
                _invalidAttributes.Add("enableTLS");
            }
        }

        private void LogInvalidAttribute(string attr)
        {
            switch (attr)
            {
                case "modelName":
                    _logger.LogError("The model ({Model}) is not a valid model", ModelName);
                    break;
                case "hostPort":
                    _logger.LogError("Host port ({Port}) is out of range", HostPort);
                    break;
                case "codePage":
                    _logger.LogError("The specified code page ({CodePage}) is not valid", CodePage);
                    break;
                case "screensDir":
                    _logger.LogError("The directory ({ScreensDir}) does not exist", ScreensDir);
                    break;
                case "verifyCert":
                    _logger.LogError("The value of the verifyCert parameter in the config file should be: yes or no");
                    break;
                case "enableTLS":
                    _logger.LogError("The value of the enableTLS parameter in the config file should be: yes or no");
                    break;
            }
        }

        /// <summary>
        /// Returns the encoding used to talk to s3270 for the given host code page (ISO-8859-1 if not listed in
        /// <see cref="EncodingLookup"/>).
        /// </summary>
        public static Encoding GetEncodingForCodePage(string codePage)
        {
            if (!EncodingLookup.TryGetValue(codePage, out var name) || name == "iso-8859-1")
            {
                return Latin1;
            }

            // On .NET Core / .NET 5+ the ISO-8859-x and KOI8 encodings come from the code pages provider
            // (built into the runtime since .NET Core 3.0); on .NET Framework they are built in.
            return System.Text.CodePagesEncodingProvider.Instance.GetEncoding(name) ?? Encoding.GetEncoding(name);
        }

        /// <summary>Writes the main settings to <paramref name="output"/> (standard output by default).</summary>
        public void PrintConfig(TextWriter? output = null)
        {
            output ??= Console.Out;
            if (!string.IsNullOrEmpty(HostName)) output.WriteLine("Host Name      : {0}", HostName);
            if (!string.IsNullOrEmpty(HostPort)) output.WriteLine("Host Port      : {0}", HostPort);
            if (!string.IsNullOrEmpty(ModelName)) output.WriteLine("Terminal Model : {0}", ModelName);
            if (!string.IsNullOrEmpty(TraceFile)) output.WriteLine("Trace File     : {0}", TraceFile);
        }

        private static bool TryParsePort(string? value, out int port) =>
            int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out port);
    }
}
