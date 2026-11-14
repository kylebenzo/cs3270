using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Cs3270.Tests
{
    public class SystemS3270ProcessTests
    {
        [Theory]
        [InlineData("abc", "abc")]
        [InlineData("", "\"\"")]
        [InlineData("a b", "\"a b\"")]
        [InlineData("a\"b", "\"a\\\"b\"")]
        [InlineData("C:\\dir with space\\", "\"C:\\dir with space\\\\\"")]
        [InlineData("a\\\\\"b c", "\"a\\\\\\\\\\\"b c\"")]
        [InlineData("C:\\path\\x", "C:\\path\\x")]
        public void QuoteArgument(string argument, string expected)
        {
            Assert.Equal(expected, SystemS3270Process.QuoteArgument(argument));
        }

        /// <summary>
        /// End-to-end through a real process: a shell script standing in for s3270 that echoes its
        /// arguments and answers every command. Unix only.
        /// </summary>
        [Fact]
        public void TalksToARealProcess()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;

            var dir = CreateFakeEmulator();
            try
            {
                using var client = new P3270Client(path: dir, codePage: "cp037");
                Assert.True(client.SendEnter());
                Assert.Equal("line one\nargs=-model 3279-2 -port 23 -charset cp037", client.GetScreen());
                Assert.True(client.IsConnected());
                Assert.True(client.EndSession());
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Fact]
        public async Task TalksToARealProcessAsync()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;

            var dir = CreateFakeEmulator();
            try
            {
                using var client = new P3270Client(path: dir);
                Assert.True(await client.SendEnterAsync());
                Assert.Equal("line one\nargs=-model 3279-2 -port 23 -charset cp037", await client.GetScreenAsync());
                Assert.True(await client.IsConnectedAsync());

                // Cancelling a command the emulator never answers gives up promptly on a real pipe.
                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
                var stopwatch = Stopwatch.StartNew();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.Emulator.DoAsync("Hang", cts.Token));
                Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(3), $"took {stopwatch.Elapsed}");
                Assert.True(client.Emulator.IsFaulted);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>Writes a shell script named like the emulator that speaks enough of the s3270 protocol.</summary>
        private static string CreateFakeEmulator()
        {
            var dir = Path.Combine(Path.GetTempPath(), "cs3270-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var script = Path.Combine(dir, P3270Client.ExecutableName);
            File.WriteAllText(script,
                "#!/bin/sh\n" +
                "echo \"started with $*\" >&2\n" +
                "while IFS= read -r cmd; do\n" +
                "  case \"$cmd\" in\n" +
                "    Quit) exit 0 ;;\n" +
                "    Hang) sleep 5 ;;\n" +
                "    'PrintText(string)') printf 'data: line one\\ndata: args=%s\\n' \"$*\" ;;\n" +
                "  esac\n" +
                "  printf 'U F U C(localhost) I 2 24 80 0 0 0x0 0.000\\nok\\n'\n" +
                "done\n");
            using (var chmod = Process.Start("chmod", $"+x \"{script}\""))
            {
                chmod!.WaitForExit();
            }

            return dir;
        }
    }
}
