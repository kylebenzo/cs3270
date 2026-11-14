using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cs3270
{
    /// <summary>
    /// A running s3270 process (or anything that speaks the s3270 scripting protocol).
    /// Commands are written to <see cref="StandardInput"/>; responses are read from <see cref="StandardOutput"/>.
    /// </summary>
    public interface IS3270Process : IDisposable
    {
        /// <summary>The stream commands are written to.</summary>
        Stream StandardInput { get; }

        /// <summary>The stream responses are read from.</summary>
        Stream StandardOutput { get; }
    }

    /// <summary>
    /// Starts an s3270 process. <paramref name="args"/>[0] is the executable, the rest are its arguments.
    /// </summary>
    public delegate IS3270Process S3270ProcessFactory(IReadOnlyList<string> args);

    /// <summary>
    /// The default <see cref="IS3270Process"/>: an operating system process started with
    /// <see cref="System.Diagnostics.Process"/>.
    /// </summary>
    public sealed class SystemS3270Process : IS3270Process
    {
        private static readonly TimeSpan ExitGracePeriod = TimeSpan.FromSeconds(2);

        private readonly Process _process;
        private readonly ILogger _logger;
        private bool _disposed;

        /// <summary>Starts the process described by <paramref name="args"/>.</summary>
        public SystemS3270Process(IReadOnlyList<string> args, ILogger? logger = null)
        {
            if (args == null) throw new ArgumentNullException(nameof(args));
            if (args.Count == 0) throw new ArgumentException("At least the executable must be given.", nameof(args));

            _logger = logger ?? NullLogger.Instance;

            var startInfo = new ProcessStartInfo
            {
                FileName = args[0],
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

#if NET
            for (var i = 1; i < args.Count; i++)
            {
                startInfo.ArgumentList.Add(args[i]);
            }
#else
            var arguments = new StringBuilder();
            for (var i = 1; i < args.Count; i++)
            {
                if (i > 1) arguments.Append(' ');
                arguments.Append(QuoteArgument(args[i]));
            }

            startInfo.Arguments = arguments.ToString();
#endif

            _process = new Process { StartInfo = startInfo };
            // s3270 reports results on stdout; stderr is drained so it can never fill up and block the emulator.
            _process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data != null) _logger.LogDebug("s3270 stderr: {Line}", e.Data);
            };
            _process.Start();
            _process.BeginErrorReadLine();
        }

        /// <inheritdoc />
        public Stream StandardInput => _process.StandardInput.BaseStream;

        /// <inheritdoc />
        public Stream StandardOutput => _process.StandardOutput.BaseStream;

        /// <summary>Gives the process a short grace period to exit, then kills it.</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                try { _process.StandardInput.Close(); } catch (IOException) { } catch (InvalidOperationException) { }
                if (!_process.HasExited && !_process.WaitForExit((int)ExitGracePeriod.TotalMilliseconds))
                {
#if NET
                    _process.Kill(entireProcessTree: true);
#else
                    _process.Kill();
#endif
                }
            }
            catch (InvalidOperationException)
            {
                // The process was never started or has already gone away.
            }
            finally
            {
                _process.Dispose();
            }
        }

        /// <summary>
        /// Quotes an argument so that it survives the Windows command line parsing rules
        /// (which .NET also applies on Unix when splitting <see cref="ProcessStartInfo.Arguments"/>).
        /// Only used by the .NET Standard build; .NET 10 uses <c>ProcessStartInfo.ArgumentList</c>.
        /// </summary>
        internal static string QuoteArgument(string argument)
        {
            if (argument.Length > 0 && argument.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0)
            {
                return argument;
            }

            var sb = new StringBuilder();
            sb.Append('"');
            for (var i = 0; i < argument.Length; i++)
            {
                var backslashes = 0;
                while (i < argument.Length && argument[i] == '\\')
                {
                    backslashes++;
                    i++;
                }

                if (i == argument.Length)
                {
                    sb.Append('\\', backslashes * 2);
                    break;
                }

                if (argument[i] == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1);
                }
                else
                {
                    sb.Append('\\', backslashes);
                }

                sb.Append(argument[i]);
            }

            sb.Append('"');
            return sb.ToString();
        }
    }
}
