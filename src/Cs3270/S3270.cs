using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cs3270
{
    /// <summary>
    /// The interface to the <c>s3270</c> executable: sends script commands and parses the replies.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every reply from s3270 consists of zero or more <c>data:</c> lines, a status line made of
    /// 12 blank-separated fields, and a final <c>ok</c> or <c>error</c> line.
    /// </para>
    /// <para>
    /// s3270 executes one command at a time, so only one command may be in progress at once; starting
    /// another (for example from a second thread, or without awaiting <see cref="DoAsync"/>) throws
    /// <see cref="InvalidOperationException"/>.
    /// </para>
    /// <para>
    /// If a <see cref="DoAsync"/> call is cancelled while waiting for the reply, the reply can no longer be
    /// matched to its command, so the instance becomes unusable (<see cref="IsFaulted"/>) and further commands
    /// throw. Prefer s3270's own timeouts (the <c>Wait</c> actions) for routine time limits.
    /// </para>
    /// </remarks>
    public sealed class S3270 : IDisposable
    {
        private const string DataPrefix = "data:";
        private const string QuitCommand = "Quit";

        private readonly IS3270Process _process;
        private readonly ILogger _logger;
        private readonly byte[] _readBuffer = new byte[4096];
        private int _readPos;
        private int _readLen;
        private int _busy;
        private volatile bool _faulted;
        private bool _quitSent;
        private bool _disposed;

        /// <summary>
        /// Starts s3270 with the given arguments.
        /// </summary>
        /// <param name="args">The executable followed by its arguments.</param>
        /// <param name="encoding">The encoding used to talk to s3270. Defaults to ISO-8859-1 (latin1).</param>
        /// <param name="logger">Optional logger.</param>
        /// <param name="processFactory">Optional factory used to start the process (e.g. for testing).</param>
        public S3270(IReadOnlyList<string> args, Encoding? encoding = null, ILogger? logger = null,
            S3270ProcessFactory? processFactory = null)
        {
            Args = args ?? throw new ArgumentNullException(nameof(args));
            Encoding = encoding ?? P3270Config.Latin1;
            _logger = logger ?? NullLogger.Instance;
            _logger.LogDebug("Calling s3270 with the following args: {Args}", string.Join(" ", args));
            _process = processFactory != null ? processFactory(args) : new SystemS3270Process(args, _logger);
        }

        /// <summary>The executable and arguments s3270 was started with.</summary>
        public IReadOnlyList<string> Args { get; }

        /// <summary>The encoding used for commands and replies.</summary>
        public Encoding Encoding { get; }

        /// <summary>
        /// The <c>data:</c> lines returned by the last command, joined with <c>\n</c>,
        /// or <c>null</c> if the last command returned no data.
        /// </summary>
        public string? Buffer { get; private set; }

        /// <summary>The status line of the last reply, or <c>null</c> before the first command.</summary>
        public StatusMessage? StatusMsg { get; private set; }

        /// <summary>The last command sent (without the trailing newline).</summary>
        public string? LastCommand { get; private set; }

        /// <summary>
        /// <c>true</c> once a command was cancelled while waiting for its reply; the instance can then only be disposed.
        /// </summary>
        public bool IsFaulted => _faulted;

        /// <summary>
        /// Executes a script command and waits for its reply.
        /// </summary>
        /// <returns><c>true</c> if s3270 answered <c>ok</c>, <c>false</c> otherwise.
        /// <c>Quit</c> always returns <c>true</c> because s3270 exits without answering.</returns>
        /// <exception cref="InvalidOperationException">Another command is in progress, or the instance is faulted.</exception>
        public bool Do(string cmd) => DoCoreAsync(cmd, useAsync: false, CancellationToken.None).GetAwaiter().GetResult();

        /// <summary>
        /// Executes a script command and asynchronously waits for its reply.
        /// </summary>
        /// <param name="cmd">The s3270 action, e.g. <c>Enter</c> or <c>String("abc")</c>.</param>
        /// <param name="cancellationToken">
        /// Cancels the wait for the reply. Cancelling after the command has been sent makes the instance unusable;
        /// see the class remarks.
        /// </param>
        /// <returns><c>true</c> if s3270 answered <c>ok</c>, <c>false</c> otherwise.
        /// <c>Quit</c> always returns <c>true</c> because s3270 exits without answering.</returns>
        /// <exception cref="InvalidOperationException">Another command is in progress, or the instance is faulted.</exception>
        /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
        public Task<bool> DoAsync(string cmd, CancellationToken cancellationToken = default) =>
            DoCoreAsync(cmd, useAsync: true, cancellationToken);

        /// <summary>
        /// Shared implementation. With <paramref name="useAsync"/> false every await completes synchronously,
        /// so the synchronous API blocks exactly like a plain synchronous method.
        /// </summary>
        private async Task<bool> DoCoreAsync(string cmd, bool useAsync, CancellationToken cancellationToken)
        {
            if (cmd == null) throw new ArgumentNullException(nameof(cmd));
            if (_disposed) throw new ObjectDisposedException(nameof(S3270));
            if (_faulted)
            {
                throw new InvalidOperationException(
                    "The s3270 session is unusable because a command was cancelled while waiting for its reply.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (Interlocked.Exchange(ref _busy, 1) == 1)
            {
                throw new InvalidOperationException(
                    "Another s3270 command is in progress. s3270 runs one command at a time; await each call before starting the next.");
            }

            try
            {
                LastCommand = cmd;
                Buffer = null;
                var bytes = Encoding.GetBytes(cmd + "\n");
                _logger.LogDebug("Sending the Command: [{Command}]", cmd);
                var stdin = _process.StandardInput;
                // Writes are not cancelled: a half-written command would corrupt the session.
                if (useAsync)
                {
                    await stdin.WriteAsync(bytes, 0, bytes.Length, CancellationToken.None).ConfigureAwait(false);
                    await stdin.FlushAsync(CancellationToken.None).ConfigureAwait(false);
                }
                else
                {
                    stdin.Write(bytes, 0, bytes.Length);
                    stdin.Flush();
                }

                if (cmd == QuitCommand)
                {
                    _quitSent = true;
                    return true;
                }

                try
                {
                    return await CheckAsync(useAsync, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    _faulted = true;
                    throw;
                }
            }
            finally
            {
                Volatile.Write(ref _busy, 0);
            }
        }

        private async Task<bool> CheckAsync(bool useAsync, CancellationToken cancellationToken)
        {
            var data = new StringBuilder();
            var hasData = false;
            string line;
            while ((line = await ReadLineAsync(useAsync, cancellationToken).ConfigureAwait(false))
                   .StartsWith(DataPrefix, StringComparison.Ordinal))
            {
                if (hasData) data.Append('\n');
                // "data: <text>" - skip the prefix and the single separating blank.
                data.Append(line.Length > DataPrefix.Length + 1 ? line.Substring(DataPrefix.Length + 1) : string.Empty);
                hasData = true;
            }

            var statusMsg = line;
            var returnMsg = await ReadLineAsync(useAsync, cancellationToken).ConfigureAwait(false);
            Buffer = hasData ? data.ToString() : null;
            StatusMsg = new StatusMessage(statusMsg);
            _logger.LogDebug("Buffer data    => [{Buffer}]", Buffer);
            _logger.LogDebug("Status message => [{Status}]", statusMsg);
            _logger.LogDebug("Return message => [{Return}]", returnMsg);
            return returnMsg == "ok";
        }

        /// <summary>
        /// Reads one line from s3270 and strips the line terminator. Returns an empty string at end of stream.
        /// </summary>
        private async Task<string> ReadLineAsync(bool useAsync, CancellationToken cancellationToken)
        {
            var line = new MemoryStream();
            while (true)
            {
                if (_readPos == _readLen)
                {
                    _readPos = 0;
                    _readLen = useAsync
                        ? await ReadAsync(cancellationToken).ConfigureAwait(false)
                        : _process.StandardOutput.Read(_readBuffer, 0, _readBuffer.Length);
                    if (_readLen <= 0)
                    {
                        _readLen = 0;
                        break;
                    }
                }

                var start = _readPos;
                var newline = Array.IndexOf(_readBuffer, (byte)'\n', start, _readLen - start);
                if (newline >= 0)
                {
                    line.Write(_readBuffer, start, newline - start);
                    _readPos = newline + 1;
                    break;
                }

                line.Write(_readBuffer, start, _readLen - start);
                _readPos = _readLen;
            }

            return Encoding.GetString(line.GetBuffer(), 0, (int)line.Length).TrimEnd('\r');
        }

        /// <summary>
        /// Reads from stdout, honouring <paramref name="cancellationToken"/> even when the underlying pipe
        /// ignores it (e.g. synchronous pipe handles on Windows).
        /// </summary>
        private async Task<int> ReadAsync(CancellationToken cancellationToken)
        {
            var readTask = _process.StandardOutput.ReadAsync(_readBuffer, 0, _readBuffer.Length, cancellationToken);
            if (readTask.IsCompleted || !cancellationToken.CanBeCanceled)
            {
                return await readTask.ConfigureAwait(false);
            }

            var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (cancellationToken.Register(state => ((TaskCompletionSource<bool>)state!).TrySetResult(true), cancelled))
            {
                if (await Task.WhenAny(readTask, cancelled.Task).ConfigureAwait(false) != readTask)
                {
                    // The session is abandoned; observe the orphaned read so its exception is not unobserved.
                    _ = readTask.ContinueWith(t => _ = t.Exception, CancellationToken.None,
                        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
                    throw new OperationCanceledException(cancellationToken);
                }
            }

            return await readTask.ConfigureAwait(false);
        }

        /// <summary>
        /// Ends the s3270 process: sends <c>Quit</c> if it has not been sent yet, then disposes the process.
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (!_quitSent)
            {
                try
                {
                    var bytes = Encoding.GetBytes(QuitCommand + "\n");
                    _process.StandardInput.Write(bytes, 0, bytes.Length);
                    _process.StandardInput.Flush();
                }
                catch (IOException)
                {
                    // The process has already exited.
                }
                catch (ObjectDisposedException)
                {
                }
                catch (NotSupportedException)
                {
                }
            }

            _process.Dispose();
        }
    }
}
