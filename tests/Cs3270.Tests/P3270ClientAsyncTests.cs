using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Cs3270.Tests
{
    public class P3270ClientAsyncTests
    {
        private const string ValidResponse = "U F U C(localhost) I 2 24 80 8 2 0x0 0.000\nok\n";
        private const string ErrorResponse = "L U U N N 2 24 80 0 0 0x0 -\nerror\n";

        private readonly FakeS3270Process _fake = new FakeS3270Process();
        private readonly P3270Client _client;

        public P3270ClientAsyncTests()
        {
            _client = new P3270Client(configFile: P3270ClientTests.TestData("p3270_ok.cfg"), processFactory: _fake.Start);
        }

        [Fact]
        public void EverySyncMethodHasAnAsyncCounterpart()
        {
            var methods = typeof(P3270Client).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            var missing = methods
                .Where(m => !m.Name.EndsWith("Async", StringComparison.Ordinal) && !m.IsSpecialName && m.Name != nameof(IDisposable.Dispose))
                .Where(m => !methods.Any(a => a.Name == m.Name + "Async"
                                              && typeof(Task).IsAssignableFrom(a.ReturnType)
                                              && a.GetParameters().Last().ParameterType == typeof(CancellationToken)))
                .Select(m => m.Name)
                .ToList();
            Assert.Empty(missing);
        }

        [Theory]
        [InlineData("Connect(B:LU01QSWJ@localhost)", nameof(P3270Client.ConnectAsync))]
        [InlineData("Disconnect", nameof(P3270Client.DisconnectAsync))]
        [InlineData("Enter", nameof(P3270Client.SendEnterAsync))]
        [InlineData("BackSpace", nameof(P3270Client.SendBackSpaceAsync))]
        [InlineData("BackTab", nameof(P3270Client.SendBackTabAsync))]
        [InlineData("Home", nameof(P3270Client.SendHomeAsync))]
        [InlineData("Tab", nameof(P3270Client.SendTabAsync))]
        [InlineData("Clear", nameof(P3270Client.ClearScreenAsync))]
        [InlineData("Delete", nameof(P3270Client.DelCharAsync))]
        [InlineData("DeleteField", nameof(P3270Client.DelFieldAsync))]
        [InlineData("DeleteWord", nameof(P3270Client.DelWordAsync))]
        [InlineData("Erase", nameof(P3270Client.EraseCharAsync))]
        [InlineData("Down", nameof(P3270Client.MoveCursorDownAsync))]
        [InlineData("Up", nameof(P3270Client.MoveCursorUpAsync))]
        [InlineData("Left", nameof(P3270Client.MoveCursorLeftAsync))]
        [InlineData("Right", nameof(P3270Client.MoveCursorRightAsync))]
        [InlineData("Home", nameof(P3270Client.MoveToFirstInputFieldAsync))]
        [InlineData("Wait(20, 3270mode)", nameof(P3270Client.WaitFor3270ModeAsync))]
        [InlineData("Wait(20, disconnect)", nameof(P3270Client.WaitForDisconnectAsync))]
        [InlineData("Wait(20, inputField)", nameof(P3270Client.WaitForFieldAsync))]
        [InlineData("Wait(20, nvtmode)", nameof(P3270Client.WaitForNVTModeAsync))]
        [InlineData("Wait(20, output)", nameof(P3270Client.WaitForOutputAsync))]
        [InlineData("Wait(20, seconds)", nameof(P3270Client.WaitForTimeoutAsync))]
        [InlineData("Wait(20, unlock)", nameof(P3270Client.WaitForUnlockAsync))]
        public async Task SimpleCommands(string cmd, string method)
        {
            _fake.Reply(ValidResponse);
            var task = (Task<bool>)typeof(P3270Client).GetMethod(method)!.Invoke(_client, new object[] { CancellationToken.None })!;
            Assert.True(await task);
            Assert.Equal(cmd + "\n", _fake.WrittenText);
        }

        [Fact]
        public async Task EndSessionAsync()
        {
            Assert.True(await _client.EndSessionAsync());
            Assert.Equal("Quit\n", _fake.WrittenText);
        }

        [Fact]
        public async Task CommandsWithArguments()
        {
            for (var i = 0; i < 10; i++) _fake.Reply(ValidResponse);
            Assert.True(await _client.SendPFAsync(7));
            Assert.True(await _client.SendPAAsync(2));
            Assert.True(await _client.MoveToAsync(5, 20));
            Assert.True(await _client.SendTextAsync("CEMT I TASK", asterisks: true));
            Assert.True(await _client.SaveScreenAsync("s.txt", "txt"));
            Assert.True(await _client.WaitForCursorAtAsync(2, 3));
            Assert.True(await _client.WaitForCursorAtOffsetAsync(100));
            Assert.True(await _client.WaitForFieldAtAsync(4, 5));
            Assert.True(await _client.WaitForFieldAtOffsetAsync(200));
            Assert.True(await _client.WaitForStringAtAsync(6, 7, "READY"));
            _fake.Reply(ValidResponse);
            Assert.True(await _client.WaitForStringAtOffsetAsync(300, "READY"));
            Assert.Equal(
                "PF(7)\nPA(2)\nMoveCursor(4, 19)\nString(\"CEMT I TASK\")\n"
                + $"PrintText(file, {Path.Combine(".", "s.txt")})\n"
                + "Wait(20, cursorAt, 2, 3)\nWait(20, cursorAt, 100)\nWait(20, inputFieldAt, 4, 5)\n"
                + "Wait(20, inputFieldAt, 200)\nWait(20, stringAt, 6, 7, READY)\nWait(20, stringAt, 300, READY)\n",
                _fake.WrittenText);
        }

        [Fact]
        public async Task InvalidArgumentsSendNothing()
        {
            Assert.False(await _client.SendPFAsync(25));
            Assert.False(await _client.SendPAAsync(4));
            Assert.False(await _client.SaveScreenAsync("x", "pdf"));
            Assert.Throws<ArgumentOutOfRangeException>(() => { _ = _client.ReadTextAreaAsync(0, 1, 1, 1); });
            Assert.Empty(_fake.Written);
        }

        [Fact]
        public async Task SendKeysAsync()
        {
            for (var i = 0; i < 3; i++) _fake.Reply(ValidResponse);
            _fake.Reply(ErrorResponse);
            Assert.False(await _client.SendKeysAsync("a\t\nzz"));
            Assert.Equal("Key(a)\nTab\nEnter\nKey(z)\n", _fake.WrittenText);
        }

        [Fact]
        public async Task ReadingAsync()
        {
            _fake.Reply("data: Hello\n" + ValidResponse);
            Assert.Equal("Hello", await _client.ReadTextAtPositionAsync(2, 3, 5));
            _fake.Reply("data: Hello\n" + ValidResponse);
            Assert.True(await _client.FoundTextAtPositionAsync(2, 3, "Hello"));
            _fake.Reply("data: abc\ndata: def\n" + ValidResponse);
            Assert.Equal(new[] { "abc", "def" }, await _client.ReadTextAreaAsync(1, 1, 2, 3));
            _fake.Reply("data: line\n" + ValidResponse);
            Assert.Equal("line", await _client.GetScreenAsync());
            _fake.Reply(ValidResponse);
            Assert.True(await _client.IsConnectedAsync());
            Assert.Equal("Ascii(1,2,5)\nAscii(1,2,5)\nAscii(0,0,2,3)\nPrintText(string)\nNoOpCommand\n", _fake.WrittenText);
        }

        [Fact]
        public async Task PrintScreenAsync()
        {
            _fake.Reply(File.ReadAllBytes(P3270ClientTests.TestData("screen.data")));
            _fake.Reply(ValidResponse);
            var output = new StringWriter { NewLine = "\n" };
            await _client.PrintScreenAsync(output);
            var expected = new string('*', 80) + "\n" + File.ReadAllText(P3270ClientTests.TestData("screen.txt")) + new string('*', 80) + "\n";
            Assert.Equal(expected, output.ToString());
        }

        [Fact]
        public async Task TrySendTextToFieldAsync()
        {
            for (var i = 0; i < 3; i++) _fake.Reply(ValidResponse);
            _fake.Reply("data: USER01\n" + ValidResponse);
            Assert.True(await _client.TrySendTextToFieldAsync("USER01", 3, 10));
            Assert.Equal("MoveCursor(2, 9)\nDeleteField\nString(\"USER01\")\nAscii(2,9,6)\n", _fake.WrittenText);
        }

        [Fact]
        public async Task AlreadyCancelledTokenSendsNothingAndDoesNotFault()
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _client.SendEnterAsync(cts.Token));
            Assert.Empty(_fake.Written);
            Assert.False(_client.Emulator.IsFaulted);
            _fake.Reply(ValidResponse);
            Assert.True(await _client.SendEnterAsync());
        }

        [Fact]
        public async Task CancellingWhileWaitingFaultsTheSession()
        {
            var fake = new FakeS3270Process(blockWhenEmpty: true);
            using var client = new P3270Client(processFactory: fake.Start);
            using var cts = new CancellationTokenSource();

            var wait = client.WaitForOutputAsync(cts.Token);
            await Task.Delay(50);
            Assert.False(wait.IsCompleted);
            cts.Cancel();

            // The fake pipe ignores the token, as Windows pipes do; the library must still give up.
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(client.Emulator.IsFaulted);
            Assert.Throws<InvalidOperationException>(() => client.SendEnter());
            await Assert.ThrowsAsync<InvalidOperationException>(() => client.SendEnterAsync());

            client.Dispose();
            Assert.True(fake.Disposed);
        }

        [Fact]
        public async Task OverlappingCommandsAreRejected()
        {
            var fake = new FakeS3270Process(blockWhenEmpty: true);
            using var client = new P3270Client(processFactory: fake.Start);

            var first = client.WaitForOutputAsync();
            await Task.Delay(50);
            Assert.Throws<InvalidOperationException>(() => client.SendEnter());
            await Assert.ThrowsAsync<InvalidOperationException>(() => client.SendEnterAsync());

            fake.Reply(ValidResponse);
            Assert.True(await first.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal("Wait(20, output)\n", fake.WrittenText);

            // The session is still usable after the rejected calls.
            fake.Reply(ValidResponse);
            Assert.True(await client.SendEnterAsync());
        }
    }
}
