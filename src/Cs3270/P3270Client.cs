using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cs3270
{
    /// <summary>
    /// A 3270 client. It drives an <c>s3270</c> process, which must be installed and on the <c>PATH</c>
    /// (or located with the <c>path</c> constructor argument).
    /// </summary>
    /// <remarks>
    /// <para>Row and column arguments are 1-origin unless stated otherwise.</para>
    /// <para>
    /// Every method has a synchronous and an <c>…Async</c> form. s3270 runs one command at a time, so await
    /// each call before starting the next; overlapping calls throw <see cref="InvalidOperationException"/>.
    /// Cancelling an <c>…Async</c> call while it waits for the host makes the client unusable
    /// (see <see cref="S3270"/>); use the <c>WaitFor…</c> methods and <see cref="Timeout"/> for routine time limits.
    /// </para>
    /// <para>Dispose the client (or call <see cref="EndSession"/>) to stop the s3270 process.</para>
    /// </remarks>
    public sealed class P3270Client : IDisposable
    {
        private static int _numOfInstances;

        private readonly ILogger _logger;

        /// <summary>
        /// Creates a client and starts s3270. Values from <paramref name="configFile"/>, if given,
        /// override <paramref name="hostName"/>, <paramref name="hostPort"/>, <paramref name="modelName"/>,
        /// <paramref name="luName"/>, <paramref name="codePage"/>, <paramref name="verifyCert"/> and
        /// <paramref name="enableTLS"/>.
        /// </summary>
        /// <param name="luName">LU name to connect with; none if <c>null</c>.</param>
        /// <param name="hostName">Host name or IP address.</param>
        /// <param name="hostPort">Host port.</param>
        /// <param name="modelName">Terminal model (3278-n or 3279-n, n in 2..5).</param>
        /// <param name="configFile">Optional configuration file.</param>
        /// <param name="verifyCert">Verify the host certificate.</param>
        /// <param name="enableTLS">Connect with TLS.</param>
        /// <param name="codePage">Host EBCDIC code page.</param>
        /// <param name="path">Directory containing the emulator (see <see cref="ExecutableName"/>); uses the <c>PATH</c> if <c>null</c>.</param>
        /// <param name="timeoutInSec">Timeout used by the <c>WaitFor*</c> methods.</param>
        /// <param name="logger">Optional logger.</param>
        /// <param name="processFactory">Optional factory used to start s3270 (e.g. for testing).</param>
        /// <exception cref="InvalidConfigurationException">The configuration is invalid.</exception>
        public P3270Client(string? luName = null, string hostName = "localhost", int hostPort = 23,
            string modelName = "3279-2", string? configFile = null, bool verifyCert = true, bool enableTLS = false,
            string codePage = "cp037", string? path = null, int timeoutInSec = 20, ILogger? logger = null,
            S3270ProcessFactory? processFactory = null)
        {
            _logger = logger ?? NullLogger.Instance;
            LuName = luName;
            HostName = hostName;
            HostPort = hostPort;
            ModelName = modelName;
            ConfigFile = configFile;
            VerifyCert = verifyCert;
            EnableTLS = enableTLS;
            Timeout = timeoutInSec;
            Path = path;

            Conf = new P3270Config(cfgFile: configFile, hostName: hostName,
                hostPort: hostPort.ToString(CultureInfo.InvariantCulture), luName: luName, modelName: modelName,
                codePage: codePage, verifyCert: verifyCert ? "yes" : "no", enableTLS: enableTLS ? "yes" : "no",
                logger: _logger);
            if (!Conf.IsValid)
            {
                throw new InvalidConfigurationException(Conf.InvalidAttributes);
            }

            Args = MakeArgs();
            Emulator = new S3270(Args, Conf.Encoding, _logger, processFactory);
            Interlocked.Increment(ref _numOfInstances);
        }

        /// <summary>The number of clients created so far.</summary>
        public static int NumOfInstances => Volatile.Read(ref _numOfInstances);

        /// <summary>
        /// The emulator executable name: <c>ws3270</c> on Windows (as shipped with wc3270), <c>s3270</c> elsewhere.
        /// </summary>
        public static string ExecutableName { get; } =
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "ws3270" : "s3270";

        /// <summary>The LU name passed to the constructor (see <see cref="Conf"/> for the effective value).</summary>
        public string? LuName { get; }

        /// <summary>The host name passed to the constructor (see <see cref="Conf"/> for the effective value).</summary>
        public string HostName { get; }

        /// <summary>The host port passed to the constructor (see <see cref="Conf"/> for the effective value).</summary>
        public int HostPort { get; }

        /// <summary>The model passed to the constructor (see <see cref="Conf"/> for the effective value).</summary>
        public string ModelName { get; }

        /// <summary>The configuration file passed to the constructor.</summary>
        public string? ConfigFile { get; }

        /// <summary>The verifyCert flag passed to the constructor (see <see cref="Conf"/> for the effective value).</summary>
        public bool VerifyCert { get; }

        /// <summary>The enableTLS flag passed to the constructor (see <see cref="Conf"/> for the effective value).</summary>
        public bool EnableTLS { get; }

        /// <summary>Directory containing the emulator executable, or <c>null</c> to use the <c>PATH</c>.</summary>
        public string? Path { get; }

        /// <summary>Timeout in seconds used by the <c>WaitFor*</c> methods.</summary>
        public int Timeout { get; set; }

        /// <summary>The effective configuration.</summary>
        public P3270Config Conf { get; }

        /// <summary>Always <c>true</c>: an invalid configuration throws from the constructor.</summary>
        public bool IsValid => Conf.IsValid;

        /// <summary>The emulator executable and arguments.</summary>
        public IReadOnlyList<string> Args { get; }

        /// <summary>The underlying s3270 interface (last data buffer and status message).</summary>
        public S3270 Emulator { get; }

        private IReadOnlyList<string> MakeArgs()
        {
            var args = new List<string> { Path == null ? ExecutableName : System.IO.Path.Combine(Path, ExecutableName) };
            args.Add("-model");
            args.Add(Conf.ModelName!);
            args.Add("-port");
            args.Add(Conf.HostPort!);
            if (!string.IsNullOrEmpty(Conf.CodePage))
            {
                args.Add("-charset");
                args.Add(Conf.CodePage!);
            }

            if (!string.IsNullOrEmpty(Conf.TraceFile))
            {
                args.Add("-trace");
                args.Add("-tracefile");
                args.Add(Conf.TraceFile!);
            }

            if (Conf.VerifyCert == "no")
            {
                args.Add("-noverifycert");
            }

            return args;
        }

        // ---------------------------------------------------------------------------------------------------
        // Plumbing. Each public method builds its command once; the sync form runs it with Do, the async form
        // with DoAsync. Multi-step methods have a single *Core(useAsync) implementation whose awaits complete
        // synchronously when useAsync is false.
        // ---------------------------------------------------------------------------------------------------

        private static string F(string format, params object[] args) =>
            string.Format(CultureInfo.InvariantCulture, format, args);

        private bool Do(string cmd) => Emulator.Do(cmd);

        private Task<bool> DoAsync(string cmd, CancellationToken cancellationToken) =>
            Emulator.DoAsync(cmd, cancellationToken);

        private Task<bool> Exec(string cmd, bool useAsync, CancellationToken cancellationToken) =>
            useAsync ? Emulator.DoAsync(cmd, cancellationToken) : Task.FromResult(Emulator.Do(cmd));

        private string Command(string cmd, string message)
        {
            _logger.LogInformation(message);
            return cmd;
        }

        private static readonly Task<bool> False = Task.FromResult(false);

        // ---- Connection --------------------------------------------------------------------------------------

        private string ConnectCommand()
        {
            var prefix = Conf.EnableTLS == "yes" ? "L:" : "B:";
            if (!string.IsNullOrEmpty(Conf.LuName))
            {
                _logger.LogInformation("Connect to host [{Host}] with LUName: [{LuName}]", Conf.HostName, Conf.LuName);
                return F("Connect({0}{1}@{2})", prefix, Conf.LuName!, Conf.HostName!);
            }

            _logger.LogInformation("Connect to host [{Host}] with no LUName", Conf.HostName);
            return F("Connect({0}{1})", prefix, Conf.HostName!);
        }

        /// <summary>Connects to the host.</summary>
        public bool Connect() => Do(ConnectCommand());

        /// <inheritdoc cref="Connect"/>
        public Task<bool> ConnectAsync(CancellationToken cancellationToken = default) =>
            DoAsync(ConnectCommand(), cancellationToken);

        private string DisconnectCommand()
        {
            _logger.LogInformation("Disconnect from host ({Host})", Conf.HostName);
            return "Disconnect";
        }

        /// <summary>Disconnects from the host.</summary>
        public bool Disconnect() => Do(DisconnectCommand());

        /// <inheritdoc cref="Disconnect"/>
        public Task<bool> DisconnectAsync(CancellationToken cancellationToken = default) =>
            DoAsync(DisconnectCommand(), cancellationToken);

        /// <summary>Ends the emulator script (s3270 exits).</summary>
        public bool EndSession() => Do(Command("Quit", "Ending the session"));

        /// <inheritdoc cref="EndSession"/>
        public Task<bool> EndSessionAsync(CancellationToken cancellationToken = default) =>
            DoAsync(Command("Quit", "Ending the session"), cancellationToken);

        /// <summary>Returns <c>true</c> if connected to the host.</summary>
        public bool IsConnected() => IsConnectedCore(false, CancellationToken.None).GetAwaiter().GetResult();

        /// <inheritdoc cref="IsConnected"/>
        public Task<bool> IsConnectedAsync(CancellationToken cancellationToken = default) =>
            IsConnectedCore(true, cancellationToken);

        private async Task<bool> IsConnectedCore(bool useAsync, CancellationToken cancellationToken)
        {
            await Exec("NoOpCommand", useAsync, cancellationToken).ConfigureAwait(false);
            return Emulator.StatusMsg?.ConnectionState == true;
        }

        // ---- AID keys ----------------------------------------------------------------------------------------

        /// <summary>Sends the Enter key.</summary>
        public bool SendEnter() => Do(Command("Enter", "Sending Enter key"));

        /// <inheritdoc cref="SendEnter"/>
        public Task<bool> SendEnterAsync(CancellationToken cancellationToken = default) =>
            DoAsync(Command("Enter", "Sending Enter key"), cancellationToken);

        private string? PFCommand(int n)
        {
            if (n >= 1 && n <= 24)
            {
                _logger.LogInformation("Sending PF key {Key} to remote host", n);
                return F("PF({0})", n);
            }

            _logger.LogError("Specified PF key ({Key}) out of the range 1..24", n);
            return null;
        }

        /// <summary>Sends a PF (Program Function) key, <paramref name="n"/> in 1..24. May block waiting for the host.</summary>
        /// <returns><c>false</c> without sending anything if <paramref name="n"/> is out of range.</returns>
        public bool SendPF(int n) => PFCommand(n) is { } cmd && Do(cmd);

        /// <inheritdoc cref="SendPF"/>
        public Task<bool> SendPFAsync(int n, CancellationToken cancellationToken = default) =>
            PFCommand(n) is { } cmd ? DoAsync(cmd, cancellationToken) : False;

        private string? PACommand(int n)
        {
            if (n >= 1 && n <= 3)
            {
                _logger.LogInformation("Sending PA key {Key} to remote host", n);
                return F("PA({0})", n);
            }

            _logger.LogError("Specified PA key ({Key}) out of the range 1..3", n);
            return null;
        }

        /// <summary>Sends a PA (Program Attention) key, <paramref name="n"/> in 1..3. May block waiting for the host.</summary>
        /// <returns><c>false</c> without sending anything if <paramref name="n"/> is out of range.</returns>
        public bool SendPA(int n) => PACommand(n) is { } cmd && Do(cmd);

        /// <inheritdoc cref="SendPA"/>
        public Task<bool> SendPAAsync(int n, CancellationToken cancellationToken = default) =>
            PACommand(n) is { } cmd ? DoAsync(cmd, cancellationToken) : False;

        /// <summary>Clears the screen. May block waiting for the host.</summary>
        public bool ClearScreen() => Do(Command("Clear", "Clear screen"));

        /// <inheritdoc cref="ClearScreen"/>
        public Task<bool> ClearScreenAsync(CancellationToken cancellationToken = default) =>
            DoAsync(Command("Clear", "Clear screen"), cancellationToken);

        // ---- Keys and text -----------------------------------------------------------------------------------

        /// <summary>Sends ASCII BS, or moves the cursor left.</summary>
        public bool SendBackSpace() => Do(Command("BackSpace", "Sending back space to remote host"));

        /// <inheritdoc cref="SendBackSpace"/>
        public Task<bool> SendBackSpaceAsync(CancellationToken cancellationToken = default) =>
            DoAsync(Command("BackSpace", "Sending back space to remote host"), cancellationToken);

        /// <summary>Sends back tab (moves to the start of the previous field).</summary>
        public bool SendBackTab() => Do(Command("BackTab", "Sending back tab to remote host"));

        /// <inheritdoc cref="SendBackTab"/>
        public Task<bool> SendBackTabAsync(CancellationToken cancellationToken = default) =>
            DoAsync(Command("BackTab", "Sending back tab to remote host"), cancellationToken);

        /// <summary>Sends the Home key.</summary>
        public bool SendHome() => Do(Command("Home", "Sending Home key to remote host"));

        /// <inheritdoc cref="SendHome"/>
        public Task<bool> SendHomeAsync(CancellationToken cancellationToken = default) =>
            DoAsync(Command("Home", "Sending Home key to remote host"), cancellationToken);

        /// <summary>Sends tab (moves to the start of the next field).</summary>
        public bool SendTab() => Do(Command("Tab", "Sending tab to remote host"));

        /// <inheritdoc cref="SendTab"/>
        public Task<bool> SendTabAsync(CancellationToken cancellationToken = default) =>
            DoAsync(Command("Tab", "Sending tab to remote host"), cancellationToken);

        /// <summary>
        /// Emulates pressing each key in <paramref name="keys"/>. <c>\n</c>, <c>\t</c> and <c>\b</c> are sent as
        /// Enter, Tab and BackSpace. May block waiting for the host.
        /// </summary>
        /// <returns><c>true</c> if every key succeeded; stops at the first failure.</returns>
        public bool SendKeys(string keys) => SendKeysCore(keys, false, CancellationToken.None).GetAwaiter().GetResult();

        /// <inheritdoc cref="SendKeys"/>
        public Task<bool> SendKeysAsync(string keys, CancellationToken cancellationToken = default) =>
            SendKeysCore(keys, true, cancellationToken);

        private async Task<bool> SendKeysCore(string keys, bool useAsync, CancellationToken cancellationToken)
        {
            if (keys == null) throw new ArgumentNullException(nameof(keys));
            _logger.LogInformation("Sending keys [{Keys}] to remote host", keys);
            foreach (var key in keys)
            {
                string cmd;
                switch (key)
                {
                    case '\n': cmd = Command("Enter", "Sending Enter key"); break;
                    case '\t': cmd = Command("Tab", "Sending tab to remote host"); break;
                    case '\b': cmd = Command("BackSpace", "Sending back space to remote host"); break;
                    default: cmd = F("Key({0})", key); break;
                }

                if (!await Exec(cmd, useAsync, cancellationToken).ConfigureAwait(false)) return false;
            }

            return true;
        }

        private string SendTextCommand(string text, bool asterisks)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            _logger.LogInformation("Send the following text: [{Text}]", asterisks ? new string('*', text.Length) : text);
            return F("String(\"{0}\")", text);
        }

        /// <summary>
        /// Sends text to the host. The text is passed to the s3270 <c>String()</c> action as is, so its
        /// backslash escapes (e.g. <c>\n</c> for Enter) apply.
        /// </summary>
        /// <param name="text">The text to type.</param>
        /// <param name="asterisks">Log the text as asterisks (e.g. for passwords).</param>
        public bool SendText(string text, bool asterisks = false) => Do(SendTextCommand(text, asterisks));

        /// <inheritdoc cref="SendText"/>
        public Task<bool> SendTextAsync(string text, bool asterisks = false, CancellationToken cancellationToken = default) =>
            DoAsync(SendTextCommand(text, asterisks), cancellationToken);

        // ---- Editing -----------------------------------------------------------------------------------------

        /// <summary>Deletes the character under the cursor.</summary>
        public bool DelChar() => Do(Command("Delete", "Deleting char"));

        /// <inheritdoc cref="DelChar"/>
        public Task<bool> DelCharAsync(CancellationToken cancellationToken = default) =>
            DoAsync(Command("Delete", "Deleting char"), cancellationToken);

        /// <summary>Deletes the entire field.</summary>
        public bool DelField() => Do(Command("DeleteField", "Deleting field"));

        /// <inheritdoc cref="DelField"/>
        public Task<bool> DelFieldAsync(CancellationToken cancellationToken = default) =>
            DoAsync(Command("DeleteField", "Deleting field"), cancellationToken);

        /// <summary>Deletes the word under the cursor.</summary>
        public bool DelWord() => Do(Command("DeleteWord", "Deleting word"));

        /// <inheritdoc cref="DelWord"/>
        public Task<bool> DelWordAsync(CancellationToken cancellationToken = default) =>
            DoAsync(Command("DeleteWord", "Deleting word"), cancellationToken);

        /// <summary>Erases the previous character (or sends ASCII BS).</summary>
        public bool EraseChar() => Do(Command("Erase", "Erase character"));

        /// <inheritdoc cref="EraseChar"/>
        public Task<bool> EraseCharAsync(CancellationToken cancellationToken = default) =>
            DoAsync(Command("Erase", "Erase character"), cancellationToken);

        // ---- Cursor ------------------------------------------------------------------------------------------

        /// <summary>Moves the cursor down.</summary>
        public bool MoveCursorDown() => Do(Command("Down", "Move cursor Down"));

        /// <inheritdoc cref="MoveCursorDown"/>
        public Task<bool> MoveCursorDownAsync(CancellationToken cancellationToken = default) =>
            DoAsync(Command("Down", "Move cursor Down"), cancellationToken);

        /// <summary>Moves the cursor up.</summary>
        public bool MoveCursorUp() => Do(Command("Up", "Move cursor Up"));

        /// <inheritdoc cref="MoveCursorUp"/>
        public Task<bool> MoveCursorUpAsync(CancellationToken cancellationToken = default) =>
            DoAsync(Command("Up", "Move cursor Up"), cancellationToken);

        /// <summary>Moves the cursor left.</summary>
        public bool MoveCursorLeft() => Do(Command("Left", "Move cursor left"));

        /// <inheritdoc cref="MoveCursorLeft"/>
        public Task<bool> MoveCursorLeftAsync(CancellationToken cancellationToken = default) =>
            DoAsync(Command("Left", "Move cursor left"), cancellationToken);

        /// <summary>Moves the cursor right.</summary>
        public bool MoveCursorRight() => Do(Command("Right", "Move cursor right"));

        /// <inheritdoc cref="MoveCursorRight"/>
        public Task<bool> MoveCursorRightAsync(CancellationToken cancellationToken = default) =>
            DoAsync(Command("Right", "Move cursor right"), cancellationToken);

        private string MoveToCommand(int row, int col)
        {
            row -= 1;
            col -= 1;
            _logger.LogInformation("Move cursor to the position ({Row},{Col})", row, col);
            return F("MoveCursor({0}, {1})", row, col);
        }

        /// <summary>Moves the cursor to (<paramref name="row"/>, <paramref name="col"/>), 1-origin.</summary>
        public bool MoveTo(int row, int col) => Do(MoveToCommand(row, col));

        /// <inheritdoc cref="MoveTo"/>
        public Task<bool> MoveToAsync(int row, int col, CancellationToken cancellationToken = default) =>
            DoAsync(MoveToCommand(row, col), cancellationToken);

        /// <summary>Moves the cursor to the first input field.</summary>
        public bool MoveToFirstInputField() => Do(Command("Home", "Move cursor to the first input field"));

        /// <inheritdoc cref="MoveToFirstInputField"/>
        public Task<bool> MoveToFirstInputFieldAsync(CancellationToken cancellationToken = default) =>
            DoAsync(Command("Home", "Move cursor to the first input field"), cancellationToken);

        // ---- Screen ------------------------------------------------------------------------------------------

        private string? SaveScreenCommand(string fileName, string dataType)
        {
            if (!string.IsNullOrEmpty(fileName) && !string.IsNullOrEmpty(Conf.ScreensDir))
            {
                fileName = System.IO.Path.Combine(Conf.ScreensDir!, fileName);
            }

            switch (dataType)
            {
                case "html":
                case "rtf":
                    _logger.LogInformation("Save an '{Type}' screen to file [{File}]", dataType, fileName);
                    return F("PrintText({0}, {1})", dataType, fileName);
                case "txt":
                    _logger.LogInformation("Save an '{Type}' screen to file [{File}]", dataType, fileName);
                    return F("PrintText(file, {0})", fileName);
                default:
                    _logger.LogError("Specified data type '{Type}' is invalid", dataType);
                    return null;
            }
        }

        /// <summary>
        /// Saves the current screen to a file in the configured screens directory (appending if it exists).
        /// </summary>
        /// <param name="fileName">File name.</param>
        /// <param name="dataType"><c>html</c>, <c>rtf</c> or <c>txt</c>.</param>
        /// <returns><c>false</c> without sending anything if <paramref name="dataType"/> is not supported.</returns>
        public bool SaveScreen(string fileName = "screen", string dataType = "html") =>
            SaveScreenCommand(fileName, dataType) is { } cmd && Do(cmd);

        /// <inheritdoc cref="SaveScreen"/>
        public Task<bool> SaveScreenAsync(string fileName = "screen", string dataType = "html",
            CancellationToken cancellationToken = default) =>
            SaveScreenCommand(fileName, dataType) is { } cmd ? DoAsync(cmd, cancellationToken) : False;

        /// <summary>Returns the current screen as text (rows separated by <c>\n</c>).</summary>
        public string? GetScreen() => GetScreenCore(false, CancellationToken.None).GetAwaiter().GetResult();

        /// <inheritdoc cref="GetScreen"/>
        public Task<string?> GetScreenAsync(CancellationToken cancellationToken = default) =>
            GetScreenCore(true, cancellationToken);

        private async Task<string?> GetScreenCore(bool useAsync, CancellationToken cancellationToken)
        {
            _logger.LogInformation("Getting the screen content in text format");
            await Exec("PrintText(string)", useAsync, cancellationToken).ConfigureAwait(false);
            return Emulator.Buffer;
        }

        /// <summary>
        /// Writes the current screen, framed by lines of asterisks, to <paramref name="output"/>
        /// (standard output by default).
        /// </summary>
        public void PrintScreen(TextWriter? output = null) =>
            PrintScreenCore(output, false, CancellationToken.None).GetAwaiter().GetResult();

        /// <inheritdoc cref="PrintScreen"/>
        public Task PrintScreenAsync(TextWriter? output = null, CancellationToken cancellationToken = default) =>
            PrintScreenCore(output, true, cancellationToken);

        private async Task PrintScreenCore(TextWriter? output, bool useAsync, CancellationToken cancellationToken)
        {
            output ??= Console.Out;
            var screen = await GetScreenCore(useAsync, cancellationToken).ConfigureAwait(false);
            var cols = Emulator.StatusMsg?.ScreenDefinition?.Cols ?? ColumnsForModel(Conf.ModelName);
            var frame = new string('*', cols);
            output.WriteLine(frame);
            output.WriteLine(screen);
            output.WriteLine(frame);
        }

        private static int ColumnsForModel(string? modelName) =>
            modelName == "3278-5" || modelName == "3279-5" ? 132 : 80;

        private string ReadTextAtPositionCommand(int row, int col, int length)
        {
            row -= 1;
            col -= 1;
            _logger.LogInformation("Reading at position ({Row},{Col})", row, col);
            return F("Ascii({0},{1},{2})", row, col, length);
        }

        /// <summary>Reads <paramref name="length"/> characters at (<paramref name="row"/>, <paramref name="col"/>), 1-origin.</summary>
        public string? ReadTextAtPosition(int row, int col, int length) =>
            ReadTextAtPositionCore(row, col, length, false, CancellationToken.None).GetAwaiter().GetResult();

        /// <inheritdoc cref="ReadTextAtPosition"/>
        public Task<string?> ReadTextAtPositionAsync(int row, int col, int length, CancellationToken cancellationToken = default) =>
            ReadTextAtPositionCore(row, col, length, true, cancellationToken);

        private async Task<string?> ReadTextAtPositionCore(int row, int col, int length, bool useAsync,
            CancellationToken cancellationToken)
        {
            await Exec(ReadTextAtPositionCommand(row, col, length), useAsync, cancellationToken).ConfigureAwait(false);
            return Emulator.Buffer;
        }

        /// <summary>
        /// Reads a rectangle of <paramref name="rows"/> × <paramref name="cols"/> characters whose top-left corner is
        /// (<paramref name="row"/>, <paramref name="col"/>), 1-origin.
        /// </summary>
        /// <returns>One string per row.</returns>
        /// <exception cref="ArgumentOutOfRangeException">An argument is less than 1.</exception>
        public IReadOnlyList<string> ReadTextArea(int row, int col, int rows, int cols) =>
            ReadTextAreaCore(row, col, rows, cols, false, CancellationToken.None).GetAwaiter().GetResult();

        /// <inheritdoc cref="ReadTextArea"/>
        public Task<IReadOnlyList<string>> ReadTextAreaAsync(int row, int col, int rows, int cols,
            CancellationToken cancellationToken = default)
        {
            // Validate eagerly so the exception is thrown by the call, not by the awaited task.
            ValidateArea(row, col, rows, cols);
            return ReadTextAreaCore(row, col, rows, cols, true, cancellationToken);
        }

        private static void ValidateArea(int row, int col, int rows, int cols)
        {
            if (row < 1 || col < 1 || rows < 1 || cols < 1)
            {
                throw new ArgumentOutOfRangeException(
                    row < 1 ? nameof(row) : col < 1 ? nameof(col) : rows < 1 ? nameof(rows) : nameof(cols),
                    "row, col, rows and cols must all be 1 or above");
            }
        }

        private async Task<IReadOnlyList<string>> ReadTextAreaCore(int row, int col, int rows, int cols, bool useAsync,
            CancellationToken cancellationToken)
        {
            ValidateArea(row, col, rows, cols);
            row -= 1;
            col -= 1;
            _logger.LogInformation("Reading area at ({Row},{Col}) with rows: {Rows} and cols: {Cols}", row, col, rows, cols);
            await Exec(F("Ascii({0},{1},{2},{3})", row, col, rows, cols), useAsync, cancellationToken).ConfigureAwait(false);
            var result = Emulator.Buffer;
            if (result == null) return Array.Empty<string>();
            return rows > 1 ? result.Split('\n') : new[] { result };
        }

        /// <summary>Returns <c>true</c> if <paramref name="text"/> is at (<paramref name="row"/>, <paramref name="col"/>).</summary>
        public bool FoundTextAtPosition(int row, int col, string text)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            return ReadTextAtPosition(row, col, text.Length) == text;
        }

        /// <inheritdoc cref="FoundTextAtPosition"/>
        public async Task<bool> FoundTextAtPositionAsync(int row, int col, string text, CancellationToken cancellationToken = default)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            return await ReadTextAtPositionAsync(row, col, text.Length, cancellationToken).ConfigureAwait(false) == text;
        }

        /// <summary>
        /// Moves to the field at (<paramref name="row"/>, <paramref name="col"/>), clears it, types
        /// <paramref name="text"/>, and returns <c>true</c> if the field then contains that text.
        /// </summary>
        public bool TrySendTextToField(string text, int row, int col) =>
            TrySendTextToFieldCore(text, row, col, false, CancellationToken.None).GetAwaiter().GetResult();

        /// <inheritdoc cref="TrySendTextToField"/>
        public Task<bool> TrySendTextToFieldAsync(string text, int row, int col, CancellationToken cancellationToken = default)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            return TrySendTextToFieldCore(text, row, col, true, cancellationToken);
        }

        private async Task<bool> TrySendTextToFieldCore(string text, int row, int col, bool useAsync,
            CancellationToken cancellationToken)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            await Exec(MoveToCommand(row, col), useAsync, cancellationToken).ConfigureAwait(false);
            await Exec(Command("DeleteField", "Deleting field"), useAsync, cancellationToken).ConfigureAwait(false);
            await Exec(SendTextCommand(text, false), useAsync, cancellationToken).ConfigureAwait(false);
            return await ReadTextAtPositionCore(row, col, text.Length, useAsync, cancellationToken).ConfigureAwait(false) == text;
        }

        // ---- Waiting -----------------------------------------------------------------------------------------

        /// <summary>Waits until the emulator is in 3270 mode.</summary>
        public bool WaitFor3270Mode() => Do(F("Wait({0}, 3270mode)", Timeout));

        /// <inheritdoc cref="WaitFor3270Mode"/>
        public Task<bool> WaitFor3270ModeAsync(CancellationToken cancellationToken = default) =>
            DoAsync(F("Wait({0}, 3270mode)", Timeout), cancellationToken);

        /// <summary>Waits until the host moves the cursor to the given row and column.</summary>
        public bool WaitForCursorAt(int row, int col) => Do(F("Wait({0}, cursorAt, {1}, {2})", Timeout, row, col));

        /// <inheritdoc cref="WaitForCursorAt"/>
        public Task<bool> WaitForCursorAtAsync(int row, int col, CancellationToken cancellationToken = default) =>
            DoAsync(F("Wait({0}, cursorAt, {1}, {2})", Timeout, row, col), cancellationToken);

        /// <summary>Waits until the host moves the cursor to the given buffer offset.</summary>
        public bool WaitForCursorAtOffset(int offset) => Do(F("Wait({0}, cursorAt, {1})", Timeout, offset));

        /// <inheritdoc cref="WaitForCursorAtOffset"/>
        public Task<bool> WaitForCursorAtOffsetAsync(int offset, CancellationToken cancellationToken = default) =>
            DoAsync(F("Wait({0}, cursorAt, {1})", Timeout, offset), cancellationToken);

        /// <summary>Waits until the host session disconnects.</summary>
        public bool WaitForDisconnect() => Do(F("Wait({0}, disconnect)", Timeout));

        /// <inheritdoc cref="WaitForDisconnect"/>
        public Task<bool> WaitForDisconnectAsync(CancellationToken cancellationToken = default) =>
            DoAsync(F("Wait({0}, disconnect)", Timeout), cancellationToken);

        /// <summary>Waits until the host creates at least one modifiable field on the screen.</summary>
        public bool WaitForField() => Do(F("Wait({0}, inputField)", Timeout));

        /// <inheritdoc cref="WaitForField"/>
        public Task<bool> WaitForFieldAsync(CancellationToken cancellationToken = default) =>
            DoAsync(F("Wait({0}, inputField)", Timeout), cancellationToken);

        /// <summary>Waits until the host creates an input field at the given row and column.</summary>
        public bool WaitForFieldAt(int row, int col) => Do(F("Wait({0}, inputFieldAt, {1}, {2})", Timeout, row, col));

        /// <inheritdoc cref="WaitForFieldAt"/>
        public Task<bool> WaitForFieldAtAsync(int row, int col, CancellationToken cancellationToken = default) =>
            DoAsync(F("Wait({0}, inputFieldAt, {1}, {2})", Timeout, row, col), cancellationToken);

        /// <summary>Waits until the host creates an input field at the given buffer offset.</summary>
        public bool WaitForFieldAtOffset(int offset) => Do(F("Wait({0}, inputFieldAt, {1})", Timeout, offset));

        /// <inheritdoc cref="WaitForFieldAtOffset"/>
        public Task<bool> WaitForFieldAtOffsetAsync(int offset, CancellationToken cancellationToken = default) =>
            DoAsync(F("Wait({0}, inputFieldAt, {1})", Timeout, offset), cancellationToken);

        /// <summary>Waits until the emulator is in NVT mode.</summary>
        public bool WaitForNVTMode() => Do(F("Wait({0}, nvtmode)", Timeout));

        /// <inheritdoc cref="WaitForNVTMode"/>
        public Task<bool> WaitForNVTModeAsync(CancellationToken cancellationToken = default) =>
            DoAsync(F("Wait({0}, nvtmode)", Timeout), cancellationToken);

        /// <summary>Waits until the host modifies the screen.</summary>
        public bool WaitForOutput() => Do(F("Wait({0}, output)", Timeout));

        /// <inheritdoc cref="WaitForOutput"/>
        public Task<bool> WaitForOutputAsync(CancellationToken cancellationToken = default) =>
            DoAsync(F("Wait({0}, output)", Timeout), cancellationToken);

        /// <summary>Waits for <see cref="Timeout"/> seconds.</summary>
        public bool WaitForTimeout() => Do(F("Wait({0}, seconds)", Timeout));

        /// <inheritdoc cref="WaitForTimeout"/>
        public Task<bool> WaitForTimeoutAsync(CancellationToken cancellationToken = default) =>
            DoAsync(F("Wait({0}, seconds)", Timeout), cancellationToken);

        /// <summary>Waits until the host writes <paramref name="text"/> at the given row and column.</summary>
        public bool WaitForStringAt(int row, int col, string text) =>
            Do(F("Wait({0}, stringAt, {1}, {2}, {3})", Timeout, row, col, text));

        /// <inheritdoc cref="WaitForStringAt"/>
        public Task<bool> WaitForStringAtAsync(int row, int col, string text, CancellationToken cancellationToken = default) =>
            DoAsync(F("Wait({0}, stringAt, {1}, {2}, {3})", Timeout, row, col, text), cancellationToken);

        /// <summary>Waits until the host writes <paramref name="text"/> at the given buffer offset.</summary>
        public bool WaitForStringAtOffset(int offset, string text) =>
            Do(F("Wait({0}, stringAt, {1}, {2})", Timeout, offset, text));

        /// <inheritdoc cref="WaitForStringAtOffset"/>
        public Task<bool> WaitForStringAtOffsetAsync(int offset, string text, CancellationToken cancellationToken = default) =>
            DoAsync(F("Wait({0}, stringAt, {1}, {2})", Timeout, offset, text), cancellationToken);

        /// <summary>Waits until the host unlocks the keyboard.</summary>
        public bool WaitForUnlock() => Do(F("Wait({0}, unlock)", Timeout));

        /// <inheritdoc cref="WaitForUnlock"/>
        public Task<bool> WaitForUnlockAsync(CancellationToken cancellationToken = default) =>
            DoAsync(F("Wait({0}, unlock)", Timeout), cancellationToken);

        /// <summary>Stops the s3270 process (sending <c>Quit</c> if <see cref="EndSession"/> was not called).</summary>
        public void Dispose() => Emulator.Dispose();
    }
}
